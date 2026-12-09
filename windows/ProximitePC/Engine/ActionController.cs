using System.Runtime.InteropServices;

namespace ProximitePC.Engine;

/// <summary>Actions systeme possibles. Jamais de deverrouillage : Windows Hello s'en charge.</summary>
public interface ISystemActions
{
    void LockWorkstation();
    void MonitorOff();
    void MonitorOn();
    void PreventSleep(bool prevent);
}

/// <summary>Implementation reelle (user32 / kernel32).</summary>
public sealed class WindowsSystemActions : ISystemActions
{
    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;
    private const uint EsDisplayRequired = 0x00000002;
    private const uint WmSyscommand = 0x0112;
    private const int ScMonitorpower = 0xF170;
    private const uint SmtoAbortIfHung = 0x0002;
    private static readonly IntPtr HwndBroadcast = new(0xFFFF);

    [DllImport("user32.dll", EntryPoint = "LockWorkStation", SetLastError = true)]
    private static extern bool LockWorkStationNative();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam,
        uint flags, uint timeout, out IntPtr result);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);

    public void LockWorkstation() => LockWorkStationNative();

    public void MonitorOff() =>
        SendMessageTimeout(HwndBroadcast, WmSyscommand, new IntPtr(ScMonitorpower), new IntPtr(2),
            SmtoAbortIfHung, 1000, out _);

    public void MonitorOn()
    {
        SendMessageTimeout(HwndBroadcast, WmSyscommand, new IntPtr(ScMonitorpower), new IntPtr(-1),
            SmtoAbortIfHung, 1000, out _);
        mouse_event(0x0001, 0, 0, 0, UIntPtr.Zero); // impulsion souris sans deplacement
    }

    public void PreventSleep(bool prevent) =>
        SetThreadExecutionState(prevent ? EsContinuous | EsSystemRequired | EsDisplayRequired : EsContinuous);
}

/// <summary>
/// Applique les decisions du moteur. SIMULATION par defaut : on journalise ce qui serait fait, sans rien faire.
/// Garde-fous en mode reel : pas de verrouillage si le telephone n'a jamais ete vu PROCHE,
/// s'il est PERDU (silence non concluant) ou si le scanner BLE est en erreur.
/// A appeler depuis un seul thread (le thread UI) : SetThreadExecutionState est lie au thread.
/// </summary>
public sealed class ActionController
{
    public const double AntiRebondSec = 5.0;

    private readonly ISystemActions _system;
    private readonly Action<string> _log;
    private Decision? _lastDecision;
    private double _lastActionT = double.NegativeInfinity;
    private bool _seenClose;
    private bool _blockedLogged;
    private bool _sleepBlocked;

    public ActionController(ISystemActions system, Action<string> log)
    {
        _system = system;
        _log = log;
    }

    /// <summary>true = actions reelles ; false (defaut) = simulation.</summary>
    public bool RealMode { get; private set; }

    /// <summary>Suspendu (assistant de calibrage) : aucune action.</summary>
    public bool Suspended { get; set; }

    public bool SeenClose => _seenClose;

    public string? LastBlockReason { get; private set; }

    public void SetRealMode(bool real)
    {
        if (real == RealMode) return;
        RealMode = real;
        // En changeant de mode, on exige de revoir le telephone PROCHE avant tout verrouillage.
        _seenClose = false;
        _blockedLogged = false;
        LastBlockReason = null;
        if (!real) ReleaseSleep();
        _log(real ? "MODE REEL active : verrouillage + extinction de l'ecran au LOIN" : "MODE SIMULATION (aucune action reelle)");
    }

    /// <summary>Appele a chaque tick avec l'etat courant.</summary>
    public void Process(EngineSnapshot snap, bool scannerError)
    {
        if (Suspended) return;
        var decision = snap.Decision;
        if (snap.Etat == ProximityState.Recherche) return;

        if (decision == Decision.Proche && snap.Etat == ProximityState.Proche) _seenClose = true;
        double now = snap.Now;

        if (decision == _lastDecision) return;

        string prefix = RealMode ? "" : "[SIMULATION] ";
        switch (decision)
        {
            case Decision.Loin:
            {
                string? blocked = null;
                if (!_seenClose) blocked = "telephone jamais vu PROCHE depuis le lancement / le changement de mode";
                else if (snap.Etat == ProximityState.Perdu) blocked = "telephone PERDU (aucune annonce) : silence non concluant";
                else if (scannerError) blocked = "scanner BLE en erreur";

                if (blocked is not null)
                {
                    LastBlockReason = blocked;
                    if (!_blockedLogged)
                    {
                        _log($"LOIN detecte mais AUCUNE action : {blocked}");
                        _blockedLogged = true;
                    }
                    return; // on retentera au prochain tick (le blocage peut disparaitre)
                }

                _blockedLogged = false;
                LastBlockReason = null;
                _log($"etat : {_lastDecision?.ToString() ?? "-"} -> LOIN");
                if (now - _lastActionT >= AntiRebondSec)
                {
                    ReleaseSleep();
                    _log(prefix + "LOIN confirme -> verrouiller la session (LockWorkStation)");
                    if (RealMode) Safe(_system.LockWorkstation);
                    _log(prefix + "LOIN confirme -> eteindre l'ecran");
                    if (RealMode) Safe(_system.MonitorOff);
                    _lastActionT = now;
                }
                break;
            }
            case Decision.Proche:
                _blockedLogged = false;
                LastBlockReason = null;
                _log($"etat : {_lastDecision?.ToString() ?? "-"} -> PROCHE");
                _log(prefix + "PROCHE -> empecher la mise en veille");
                if (RealMode)
                {
                    Safe(() => _system.PreventSleep(true));
                    _sleepBlocked = true;
                }
                if (now - _lastActionT >= AntiRebondSec)
                {
                    _log(prefix + "PROCHE -> rallumer l'ecran");
                    if (RealMode) Safe(_system.MonitorOn);
                    _lastActionT = now;
                }
                break;
            default:
                _blockedLogged = false;
                _log($"etat : {_lastDecision?.ToString() ?? "-"} -> HESITANT (aucune action)");
                ReleaseSleep();
                break;
        }
        _lastDecision = decision;
    }

    /// <summary>A appeler a la fermeture : rend la gestion de la veille a Windows.</summary>
    public void Shutdown() => ReleaseSleep();

    private void ReleaseSleep()
    {
        if (!_sleepBlocked) return;
        _sleepBlocked = false;
        Safe(() => _system.PreventSleep(false));
        _log((RealMode ? "" : "[SIMULATION] ") + "plus PROCHE -> la veille est rendue a Windows");
    }

    private void Safe(Action a)
    {
        try { a(); }
        catch (Exception ex) { _log("erreur action systeme : " + ex.GetType().Name); }
    }
}
