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
        mouse_event(0x0001, 0, 0, 0, UIntPtr.Zero);
    }

    public void PreventSleep(bool prevent) =>
        _ = SetThreadExecutionState(prevent ? EsContinuous | EsSystemRequired | EsDisplayRequired : EsContinuous);
}

/// <summary>
/// Applique les decisions du moteur. SIMULATION par defaut (jamais persistee).
/// Garde-fous : doute (non authentifie / PERDU / scanner) = jamais de verrouillage ;
/// PROCHE stable ≥ 5 s requis avant tout verrouillage ; au plus un verrouillage / 2 min ;
/// apres un verrouillage, il faut a nouveau un PROCHE stable.
/// </summary>
public sealed class ActionController
{
    public const double AntiRebondSec = 5.0;
    public const double StableProcheSec = 5.0;
    public const double MinLockIntervalSec = 120.0;

    private readonly ISystemActions _system;
    private readonly Action<string> _log;
    private Decision? _lastDecision;
    private double _lastActionT = double.NegativeInfinity;
    private double _lastLockT = double.NegativeInfinity;
    private double? _procheSince;
    private bool _seenClose;
    private bool _blockedLogged;
    private bool _sleepBlocked;

    public ActionController(ISystemActions system, Action<string> log)
    {
        _system = system;
        _log = log;
    }

    /// <summary>true = actions reelles ; false (defaut) = simulation. Jamais persiste.</summary>
    public bool RealMode { get; private set; }

    public bool Suspended { get; set; }

    public bool SeenClose => _seenClose;

    public string? LastBlockReason { get; private set; }

    /// <summary>Secondes de PROCHE stable accumulées (0 si hors PROCHE).</summary>
    public double StableProcheElapsed(EngineSnapshot snap) =>
        _procheSince is null ? 0 : Math.Max(0, snap.Now - _procheSince.Value);

    /// <summary>Secondes restantes avant qu'un nouveau verrouillage soit autorisé (garde 2 min).</summary>
    public double LockCooldownLeft(EngineSnapshot snap) =>
        Math.Max(0, MinLockIntervalSec - (snap.Now - _lastLockT));

    /// <summary>Ligne journal FSM même sans changement d'état (niveau détaillé).</summary>
    public string DescribeFsmTick(EngineSnapshot snap, bool scannerError, bool authenticated)
    {
        double avantLoin = snap.SousLoin
            ? Math.Max(0, snap.ConfirmRequis - snap.ConfirmEcoule)
            : 0;
        string? doute = LockBlockReason(snap, scannerError, authenticated);
        return
            $"etat={snap.Etat} decision={snap.Decision} raison={(doute ?? "ok")} " +
            $"seuils_confirm={snap.ConfirmEcoule:0.0}/{snap.ConfirmRequis:0.0}s " +
            $"temps_avant_loin={avantLoin:0.0}s " +
            $"stable_proche={StableProcheElapsed(snap):0.0}/{StableProcheSec:0}s seenClose={_seenClose} " +
            $"cooldown_verrou={LockCooldownLeft(snap):0.0}s " +
            $"p75={Fmt(snap.Haut)} p45={Fmt(snap.Bas)} pente={Fmt(snap.Pente)} n={snap.AnnoncesFenetre}";
    }

    public void SetRealMode(bool real)
    {
        if (real == RealMode) return;
        RealMode = real;
        _seenClose = false;
        _procheSince = null;
        _blockedLogged = false;
        LastBlockReason = null;
        if (!real) ReleaseSleep();
        _log(real ? "MODE REEL active : verrouillage + extinction de l'ecran au LOIN" : "MODE SIMULATION (aucune action reelle)");
    }

    /// <summary>Appele a chaque tick avec l'etat courant.</summary>
    public void Process(EngineSnapshot snap, bool scannerError, bool authenticated = true)
    {
        if (Suspended) return;
        var decision = snap.Decision;
        if (snap.Etat == ProximityState.Recherche) return;

        TrackStableProche(snap);

        if (decision == _lastDecision) return;

        string prefix = RealMode ? "" : "[SIMULATION] ";
        switch (decision)
        {
            case Decision.Loin:
            {
                string? blocked = LockBlockReason(snap, scannerError, authenticated);
                if (blocked is not null)
                {
                    LastBlockReason = blocked;
                    if (!_blockedLogged)
                    {
                        _log($"LOIN detecte mais AUCUNE action : {blocked}");
                        _blockedLogged = true;
                    }
                    return;
                }

                _blockedLogged = false;
                LastBlockReason = null;
                _log($"transition {_lastDecision?.ToString() ?? "-"} -> LOIN · {DescribeSnap(snap)}");
                if (snap.Now - _lastActionT >= AntiRebondSec)
                {
                    ReleaseSleep();
                    _log(prefix + $"verrouillage autorisé · {DescribeSnap(snap)} → LockWorkStation");
                    if (RealMode) Safe(_system.LockWorkstation);
                    _log(prefix + "LOIN confirmé → éteindre l'écran");
                    if (RealMode) Safe(_system.MonitorOff);
                    _lastActionT = snap.Now;
                    _lastLockT = snap.Now;
                    // Exiger a nouveau un PROCHE stable avant tout autre verrouillage.
                    _seenClose = false;
                    _procheSince = null;
                }
                break;
            }
            case Decision.Proche:
                _blockedLogged = false;
                LastBlockReason = null;
                _log($"transition {_lastDecision?.ToString() ?? "-"} -> PROCHE · {DescribeSnap(snap)}");
                _log(prefix + "PROCHE → empêcher la mise en veille");
                if (RealMode)
                {
                    Safe(() => _system.PreventSleep(true));
                    _sleepBlocked = true;
                }
                if (snap.Now - _lastActionT >= AntiRebondSec)
                {
                    _log(prefix + "PROCHE → rallumer l'écran");
                    if (RealMode) Safe(_system.MonitorOn);
                    _lastActionT = snap.Now;
                }
                break;
            default:
                _blockedLogged = false;
                _log($"transition {_lastDecision?.ToString() ?? "-"} -> HÉSITANT (aucune action) · {DescribeSnap(snap)}");
                ReleaseSleep();
                break;
        }
        _lastDecision = decision;
    }

    public void Shutdown() => ReleaseSleep();

    private void TrackStableProche(EngineSnapshot snap)
    {
        if (snap.Decision == Decision.Proche && snap.Etat == ProximityState.Proche)
        {
            _procheSince ??= snap.Now;
            if (snap.Now - _procheSince.Value >= StableProcheSec)
                _seenClose = true;
        }
        else
        {
            _procheSince = null;
        }
    }

    private string? LockBlockReason(EngineSnapshot snap, bool scannerError, bool authenticated)
    {
        if (!authenticated) return "signal non authentifie (doute) : aucune action";
        if (!_seenClose) return "telephone pas encore vu PROCHE de facon stable (≥ 5 s) depuis le lancement / le dernier verrouillage";
        if (snap.Etat == ProximityState.Perdu) return "telephone PERDU (aucune annonce) : silence non concluant";
        if (scannerError) return "scanner BLE en erreur";
        if (snap.Now - _lastLockT < MinLockIntervalSec)
            return $"au plus un verrouillage toutes les {MinLockIntervalSec:0} s (dernier il y a {snap.Now - _lastLockT:0.0} s)";
        return null;
    }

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
        catch (Exception ex) { _log("erreur action systeme : " + ex.GetType().FullName + " — " + ex.Message + Environment.NewLine + ex.StackTrace); }
    }

    private static string DescribeSnap(EngineSnapshot s) =>
        $"etat={s.Etat} p75={Fmt(s.Haut)} p45={Fmt(s.Bas)} pente={Fmt(s.Pente)} " +
        $"n={s.AnnoncesFenetre} taux={s.AnnoncesParSec:0.00}/s confirm={s.ConfirmEcoule:0.0}/{s.ConfirmRequis:0.0}s";

    private static string Fmt(double? v) => v is null ? "–" : v.Value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
}
