using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ProximitePC.Engine;

/// <summary>Actions systeme possibles. Jamais de deverrouillage : Windows Hello s'en charge.</summary>
public interface ISystemActions
{
    void LockWorkstation();
    /// <summary>Réveil écran sans commande MonitorPower (entrée minimale / ES_DISPLAY_REQUIRED ponctuel).</summary>
    void WakeDisplay();
    /// <summary>
    /// Maintient le scan actif en mode réel (PowerRequest System+Execution, sans Display).
    /// Libérée en simulation / arrêt. N'empêche pas une veille manuelle utilisateur.
    /// </summary>
    void SetScanPowerHold(bool hold);
}

/// <summary>Implementation reelle (user32 / kernel32). Aucune extinction ecran forcee ni mise en veille programmee.</summary>
public sealed class WindowsSystemActions : ISystemActions, IDisposable
{
    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;
    private const uint EsDisplayRequired = 0x00000002;
    private const uint PowerRequestContextVersion = 0;
    private const uint PowerRequestContextSimpleString = 0x1;
    private const int PowerRequestSystemRequired = 1;
    private const int PowerRequestExecutionRequired = 3;
    private const uint InputMouse = 0;
    private const uint MouseeventfMove = 0x0001;
    private const uint MouseeventfMoveNoCoalesce = 0x2000;

    private readonly object _holdLock = new();
    private IntPtr _powerRequest = IntPtr.Zero;
    private bool _holdActive;
    private CancellationTokenSource? _wakeCts;

    [DllImport("user32.dll", EntryPoint = "LockWorkStation", SetLastError = true)]
    private static extern bool LockWorkStationNative();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SetThreadExecutionState(uint flags);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr PowerCreateRequest(ref ReasonContext context);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool PowerSetRequest(IntPtr powerRequest, int requestType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool PowerClearRequest(IntPtr powerRequest, int requestType);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    public void LockWorkstation() => LockWorkStationNative();

    public void WakeDisplay()
    {
        // Impulsion souris relative 0/1 px puis retour — sans commande MonitorPower.
        var inputs = new INPUT[2];
        inputs[0] = MouseMove(0, 1);
        inputs[1] = MouseMove(0, -1);
        _ = SendInput(2, inputs, Marshal.SizeOf<INPUT>());

        // ES_DISPLAY_REQUIRED ponctuel (~1 s), sans maintenir l'écran allumé en continu.
        _ = SetThreadExecutionState(EsContinuous | EsSystemRequired | EsDisplayRequired);
        _wakeCts?.Cancel();
        _wakeCts = new CancellationTokenSource();
        var token = _wakeCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(1000, token).ConfigureAwait(false);
                // Rétablit CONTINUOUS ; le hold PowerRequest (si actif) reste la source de vérité scan.
                _ = SetThreadExecutionState(EsContinuous);
            }
            catch (OperationCanceledException) { /* nouveau réveil */ }
        }, token);
    }

    public void SetScanPowerHold(bool hold)
    {
        lock (_holdLock)
        {
            if (hold)
            {
                if (_holdActive) return;
                if (!TryAcquirePowerRequest())
                {
                    // Fallback : thread dédié ES_SYSTEM_REQUIRED (jamais ES_DISPLAY_REQUIRED en continu).
                    _ = SetThreadExecutionState(EsContinuous | EsSystemRequired);
                }
                _holdActive = true;
            }
            else
            {
                if (!_holdActive) return;
                ReleasePowerRequest();
                _ = SetThreadExecutionState(EsContinuous);
                _holdActive = false;
            }
        }
    }

    public void Dispose()
    {
        _wakeCts?.Cancel();
        _wakeCts?.Dispose();
        SetScanPowerHold(false);
    }

    private bool TryAcquirePowerRequest()
    {
        var ctx = new ReasonContext
        {
            Version = PowerRequestContextVersion,
            Flags = PowerRequestContextSimpleString,
            SimpleReasonString = "ProximitePC scan BLE (mode reel)",
        };
        IntPtr req = PowerCreateRequest(ref ctx);
        if (req == IntPtr.Zero || req == new IntPtr(-1))
            return false;
        if (!PowerSetRequest(req, PowerRequestSystemRequired) ||
            !PowerSetRequest(req, PowerRequestExecutionRequired))
        {
            CloseHandle(req);
            return false;
        }
        _powerRequest = req;
        return true;
    }

    private void ReleasePowerRequest()
    {
        if (_powerRequest == IntPtr.Zero) return;
        _ = PowerClearRequest(_powerRequest, PowerRequestExecutionRequired);
        _ = PowerClearRequest(_powerRequest, PowerRequestSystemRequired);
        _ = CloseHandle(_powerRequest);
        _powerRequest = IntPtr.Zero;
    }

    private static INPUT MouseMove(int dx, int dy) => new()
    {
        type = InputMouse,
        U = new InputUnion
        {
            mi = new MOUSEINPUT
            {
                dx = dx,
                dy = dy,
                mouseData = 0,
                dwFlags = MouseeventfMove | MouseeventfMoveNoCoalesce,
                time = 0,
                dwExtraInfo = UIntPtr.Zero,
            },
        },
    };

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ReasonContext
    {
        public uint Version;
        public uint Flags;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string SimpleReasonString;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public UIntPtr dwExtraInfo;
    }
}

/// <summary>
/// Applique les decisions du moteur. Part en simulation jusqu'à <see cref="SetRealMode"/> ;
/// la persistance du choix est dans <c>ProximitySettings.ModeReel</c> (défaut true).
/// Garde-fous : scanner en erreur = jamais de verrouillage ; PROCHE stable ≥ 5 s requis ;
/// au plus un verrouillage / 2 min ; apres un verrouillage, il faut a nouveau un PROCHE stable.
/// Silence (PERDU) apres PROCHE stable → verrouillage (decision LOIN) : le drapeau
/// « non authentifie » ne bloque pas ce cas (plus d'annonce recente par definition).
/// LOIN = LockWorkStation uniquement (pas d'extinction ecran forcee : veille moderne).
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
    private bool _powerHoldActive;

    public ActionController(ISystemActions system, Action<string> log)
    {
        _system = system;
        _log = log;
    }

    /// <summary>true = actions reelles ; false = simulation (état runtime ; persistance = ModeReel).</summary>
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
        string raison = doute
            ?? snap.RaisonLoin
            ?? (snap.Decision == Decision.Loin ? "ok" : "ok");
        return
            $"etat={snap.Etat} decision={snap.Decision} raison={raison} " +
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
        if (real)
        {
            AcquirePowerHold();
            _log("MODE REEL active : verrouillage (LockWorkStation) au LOIN — pas d'extinction ecran forcee");
        }
        else
        {
            ReleasePowerHold();
            _log("MODE SIMULATION (aucune action reelle)");
        }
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
                string detail = string.IsNullOrEmpty(snap.RaisonLoin) ? DescribeSnap(snap) : snap.RaisonLoin!;
                _log($"transition {_lastDecision?.ToString() ?? "-"} -> LOIN · {detail}");
                if (snap.Now - _lastActionT >= AntiRebondSec)
                {
                    _log(prefix + $"verrouillage autorisé · {detail} → LockWorkStation");
                    if (RealMode) Safe(_system.LockWorkstation);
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
                // Réveil immédiat à la 1re transition PROCHE (pas d'anti-rebond écran).
                _log(prefix + "PROCHE → réveil écran (SendInput / ES_DISPLAY_REQUIRED ponctuel, sans MonitorPower)");
                if (RealMode)
                {
                    var t0 = Stopwatch.GetTimestamp();
                    Safe(_system.WakeDisplay);
                    double ms = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
                    _log($"réveil écran demandé · délai appel={ms:0.0} ms (annonce→WakeDisplay)");
                }
                if (snap.Now - _lastActionT >= AntiRebondSec)
                    _lastActionT = snap.Now;
                break;
            default:
                _blockedLogged = false;
                _log($"transition {_lastDecision?.ToString() ?? "-"} -> HÉSITANT (aucune action) · {DescribeSnap(snap)}");
                break;
        }
        _lastDecision = decision;
    }

    public void Shutdown() => ReleasePowerHold();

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
        // Silence (PERDU) + décision LOIN : authenticated est faux par construction
        // (aucune annonce dans PerduApresSec) — ne pas traiter comme « doute ».
        bool silenceLoin = snap.Etat == ProximityState.Perdu && snap.Decision == Decision.Loin;
        if (!authenticated && !silenceLoin)
            return "signal non authentifie (doute) : aucune action";
        if (!_seenClose)
            return "telephone pas encore vu PROCHE de facon stable (≥ 5 s) depuis le lancement / le dernier verrouillage";
        // Panne scanner PC ≠ absence du téléphone : toujours bloquer.
        if (scannerError)
            return "scanner BLE en erreur (panne PC) : aucune action — pas une absence du téléphone";
        if (snap.Now - _lastLockT < MinLockIntervalSec)
            return $"au plus un verrouillage toutes les {MinLockIntervalSec:0} s (dernier il y a {snap.Now - _lastLockT:0.0} s)";
        return null;
    }

    private void AcquirePowerHold()
    {
        if (_powerHoldActive) return;
        Safe(() => _system.SetScanPowerHold(true));
        _powerHoldActive = true;
        _log("demande alimentation scan : prise (SystemRequired + ExecutionRequired, sans DisplayRequired)");
    }

    private void ReleasePowerHold()
    {
        if (!_powerHoldActive) return;
        _powerHoldActive = false;
        Safe(() => _system.SetScanPowerHold(false));
        _log((RealMode ? "" : "[SIMULATION] ") + "demande alimentation scan : libérée");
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
