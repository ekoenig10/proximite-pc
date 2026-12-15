using System.Collections.Concurrent;
using System.IO;
using ProximitePC.Ble;
using ProximitePC.Engine;
using ProximitePC.ViewModels;

namespace ProximitePC.Services;

/// <summary>Boucle BLE → moteur → FSM (hors contrôles WPF).</summary>
public sealed class ProximityRuntime
{
    private readonly IBleAdvertisementSource _ble;
    private readonly Journal _journal;
    private readonly DeviceAnon _deviceAnon = new();
    private readonly AdvertisementDeduper _deduper = new();
    private readonly ConcurrentDictionary<ulong, double> _devices = new();
    private readonly object _authLock = new();

    private ProximitySettings _settings;
    private ProximityEngine _engine;
    private ActionController _controller;
    private PxkVerifier _verifier;

    private double? _lastAuthT;
    private ApkVersionOnlyAccept.AuthMemory? _lastPhoneAuth;
    private double _lastRejectLogT = double.NegativeInfinity;
    private ProximityState? _lastLoggedEtat;
    private double _lastRateLogT = double.NegativeInfinity;
    private double _lastQuietVerboseT = double.NegativeInfinity;
    private double _lastNonPxkFarLogT = double.NegativeInfinity;
    /// <summary>En LOIN/PERDU : cadence max des lignes Detailed (filtre/fsm/graph/non-PXK1).</summary>
    public const double QuietFarVerboseIntervalSec = 60.0;
    private volatile bool _scannerOk = true;
    private string _scannerMsg = "démarrage…";
    private double _lastForcedSample = double.NegativeInfinity;
    private double _lastTickMono;
    /// <summary>Trou de minuteur au-delà duquel on traite comme une reprise de veille.</summary>
    public const double SleepGapThresholdSec = 10.0;

    private volatile bool _uiRefreshPending;
    private double? _forceRssi;
    private bool _forcePerdu;
    private double? _measureRateSec;
    private string? _measureOutPath;
    private long _measureAuthCount;
    private long _measureUniqueCount;
    private long _measureDupCount;
    private double _measureStartT = double.NaN;
    private readonly ApkVersionStore _apkVersionStore;

    public ProximityRuntime(IBleAdvertisementSource ble, Journal journal, ProximitySettings settings, PxkVerifier verifier,
        ApkVersionStore? apkVersionStore = null)
    {
        _ble = ble;
        _journal = journal;
        _settings = settings;
        _engine = new ProximityEngine(settings);
        _verifier = verifier;
        _apkVersionStore = apkVersionStore ?? new ApkVersionStore();
        _controller = CreateController();
        _ble.Advertisement += OnAdvertisement;
        _ble.StatusChanged += OnScannerStatus;
    }

    public Journal Journal => _journal;
    public IBleAdvertisementSource Ble => _ble;
    public ProximityEngine Engine => _engine;
    public ActionController Controller => _controller;
    public AdvertisementDeduper Deduper => _deduper;
    public ApkVersionStore ApkVersions => _apkVersionStore;
    public ProximitySettings Settings
    {
        get => _settings;
        set => _settings = value;
    }

    public PxkVerifier Verifier
    {
        get => _verifier;
        set => _verifier = value;
    }

    public EngineSnapshot? LastSnap { get; private set; }
    public bool ScannerOk => _scannerOk;
    public string ScannerMsg => _scannerMsg;

    public double? ForceRssi { get => _forceRssi; set => _forceRssi = value; }
    public bool ForcePerdu { get => _forcePerdu; set => _forcePerdu = value; }
    public double? MeasureRateSec { get => _measureRateSec; set => _measureRateSec = value; }
    public string? MeasureOutPath { get => _measureOutPath; set => _measureOutPath = value; }

    public event Action<double>? SampleAcceptedForCalibration;
    public event Action? UiRefreshRequested;
    /// <summary>
    /// Annonce PXK1 authentifiée alors que le téléphone est encore « présent » pour le Bridge
    /// (PROCHE ou HÉSITANT — pas LOIN/PERDU). L’HÉSITANT doit continuer à rafraîchir le jeton
    /// (fenêtre 2 s) pendant que LogonUI décide d’autologon.
    /// </summary>
    public event Action? AuthenticatedProche;

    public void StartBle() => _ble.Start();

    public void StartMeasureRate()
    {
        _measureStartT = MonoClock.Now;
        _measureAuthCount = 0;
        _measureUniqueCount = 0;
        _measureDupCount = 0;
        _journal.Write($"mesure annonces/s démarrée ({_measureRateSec:0} s)…");
    }

    public void RequestUiRefresh()
    {
        if (_uiRefreshPending) return;
        _uiRefreshPending = true;
        UiRefreshRequested?.Invoke();
    }

    public void ClearUiRefreshPending() => _uiRefreshPending = false;

    public MainWindowViewModel BuildViewModel(EngineSnapshot s, double now)
    {
        double? authAge;
        lock (_authLock) authAge = _lastAuthT is null ? null : now - _lastAuthT.Value;
        bool authenticated = authAge is not null && authAge.Value <= _settings.PerduApresSec;
        int deviceCount = _devices.Count(kv => now - kv.Value <= 10);
        var ctx = new ProximityDisplayContext(
            _settings, _scannerOk, _scannerMsg, _verifier, _controller, deviceCount, now, authenticated);
        return ProximityDisplayMapper.Map(s, ctx);
    }

    /// <summary>Reprise après veille (PowerMode) ou trou de minuteur : ignore le silence de veille.</summary>
    public void NotifyResumeAfterGap(double gapSec)
    {
        if (gapSec < SleepGapThresholdSec) return;
        double now = MonoClock.Now;
        _engine.IgnoreSleepSilence(now);
        _lastTickMono = now;
        _journal.Info(LogCategory.Sys, $"reprise après {gapSec:0.#} s : silence de veille ignoré");
    }

    /// <summary>Événement PowerModes.Resume : estime le trou via le dernier tick moteur.</summary>
    public void NotifyPowerResume()
    {
        double now = MonoClock.Now;
        double gap = _lastTickMono > 0 ? now - _lastTickMono : SleepGapThresholdSec + 1;
        NotifyResumeAfterGap(Math.Max(gap, SleepGapThresholdSec + 0.1));
    }

    public void Tick()
    {
        double now = MonoClock.Now;
        if (_lastTickMono > 0)
        {
            double gap = now - _lastTickMono;
            if (gap > SleepGapThresholdSec)
                NotifyResumeAfterGap(gap);
        }
        _lastTickMono = now;

        // --force-rssi (captures / tests) : injecte un RSSI fixe sans générateur de démo.
        if (_forceRssi is not null && !_forcePerdu && now - _lastForcedSample >= 0.25)
        {
            _lastForcedSample = now;
            AcceptSample(now, _forceRssi.Value);
            lock (_authLock) _lastAuthT = now;
        }
        else if (_forceRssi is not null && _forcePerdu)
        {
            lock (_authLock) _lastAuthT = null;
        }

        var snap = _engine.Evaluate(now);
        LastSnap = snap;
        bool authenticated;
        lock (_authLock)
            authenticated = _lastAuthT is not null && now - _lastAuthT.Value <= _settings.PerduApresSec;
        bool scannerError = !_scannerOk;
        _controller.Process(snap, scannerError: scannerError, authenticated: authenticated);

        // LOIN/PERDU : ne pas saturer la rotation (nuit = millions de ticks identiques).
        bool quietFar = snap.Decision == Decision.Loin || snap.Etat is ProximityState.Loin or ProximityState.Perdu;
        bool emitVerbose = !quietFar || now - _lastQuietVerboseT >= QuietFarVerboseIntervalSec;
        if (emitVerbose)
        {
            if (quietFar)
                _lastQuietVerboseT = now;
            _journal.Detailed(LogCategory.Filtre,
                $"t_ms={(long)(now * 1000)} p75={snap.Haut?.ToString("0.0") ?? "–"} p45={snap.Bas?.ToString("0.0") ?? "–"} " +
                $"pente={snap.Pente?.ToString("0.0") ?? "–"} n={snap.AnnoncesFenetre} hampel_rejet={snap.HampelRejects} " +
                $"rssi_brut={snap.Dernier?.ToString("0.0") ?? "–"} decision={snap.Decision}");
            _journal.Detailed(LogCategory.Fsm, _controller.DescribeFsmTick(snap, scannerError, authenticated));
            _journal.Detailed(LogCategory.Graph,
                $"t_ms={(long)(now * 1000)} rssi_brut={snap.Dernier?.ToString("0.0") ?? "–"} " +
                $"rssi_filtre={snap.Haut?.ToString("0.0") ?? "–"} decision={snap.Decision} etat={snap.Etat}");
        }

        if (_lastLoggedEtat != snap.Etat)
        {
            _journal.Info(LogCategory.Fsm,
                $"état UI {_lastLoggedEtat?.ToString() ?? "–"} → {snap.Etat} · " +
                $"p75={snap.Haut?.ToString("0.0") ?? "–"} p45={snap.Bas?.ToString("0.0") ?? "–"} " +
                $"pente={snap.Pente?.ToString("0.0") ?? "–"} n={snap.AnnoncesFenetre} " +
                $"seuils={_settings.EntreeProche:0}/{_settings.SortieProche:0}/{_settings.Loin:0} fenêtre={_settings.FenetreSec:0.##}s");
            _lastLoggedEtat = snap.Etat;
        }
        if (now - _lastRateLogT >= 30)
        {
            _lastRateLogT = now;
            _journal.Detailed(LogCategory.Ble,
                $"taux uniques={snap.AnnoncesParSec:0.00}/s échantillons={snap.Total} " +
                $"auth_vus={_deduper.TotalSeen} uniques={_deduper.TotalUnique} doublons={_deduper.TotalDuplicates}");
        }

        foreach (var kv in _devices)
            if (now - kv.Value > 30) _devices.TryRemove(kv.Key, out _);
    }

    public void FinishMeasureRate()
    {
        double elapsed = MonoClock.Now - _measureStartT;
        if (elapsed < 0.5) elapsed = _measureRateSec ?? 1;
        double authPerSec = _measureAuthCount / elapsed;
        double uniquePerSec = _measureUniqueCount / elapsed;
        double dupPerSec = _measureDupCount / elapsed;
        double rawPerSec = _ble.TotalReceived / elapsed;
        double pxkPerSec = _ble.TotalPxkPayloads / elapsed;
        string line =
            $"mesure annonces/s : authentifiees={authPerSec:0.00}/s (n={_measureAuthCount}) ; " +
            $"uniques={uniquePerSec:0.00}/s (n={_measureUniqueCount}) ; " +
            $"doublons_ignores={dupPerSec:0.00}/s (n={_measureDupCount}, gap={AdvertisementDeduper.GapMs:0} ms) ; " +
            $"filtres_echantillons={_engine.Evaluate(MonoClock.Now).Total} ; " +
            $"payloads 0xFFFF={pxkPerSec:0.00}/s (n={_ble.TotalPxkPayloads}) ; " +
            $"annonces BLE brutes={rawPerSec:0.00}/s (n={_ble.TotalReceived}) ; duree={elapsed:0.0}s";
        _journal.Write(line);
        if (_measureOutPath is not null)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_measureOutPath))!);
                File.WriteAllText(_measureOutPath, line + Environment.NewLine);
            }
            catch { /* optionnel */ }
        }
    }

    /// <summary>Suspend / reprise (calibrage, etc.).</summary>
    public void SuspendController(bool suspended) => _controller.Suspended = suspended;

    public void ApplySettings(ProximitySettings s)
    {
        _settings = s;
        _engine.UpdateSettings(s);
    }

    public void ResetEngineAfterKeyChange()
    {
        _engine.Reset();
        lock (_authLock) _lastAuthT = null;
    }

    public bool IsAuthenticatedWithin(double seconds)
    {
        lock (_authLock) return _lastAuthT is not null && MonoClock.Now - _lastAuthT.Value <= seconds;
    }

    public void ShutdownController() => _controller.Shutdown();

    private ActionController CreateController() =>
        new(new WindowsSystemActions(), msg => _journal.Write(LogLevel.Info, LogCategory.Fsm, msg));

    private void AcceptSample(double t, double rssi)
    {
        _engine.AddSample(t, rssi);
        SampleAcceptedForCalibration?.Invoke(rssi);
    }

    private void OnAdvertisement(BleAdvertisement a)
    {
        _devices[a.Address] = a.T;
        string anon = _deviceAnon.Hash(a.Address);
        long tMs = (long)(a.T * 1000);

        var v = _verifier;

        if (a.Pxk is null)
        {
            HandleNonPxkFrame(a, anon, tMs, v);
            return;
        }

        if (!v.HasKey)
        {
            _journal.Detailed(LogCategory.Ble,
                $"t_ms={tMs} rssi={a.Rssi} bt={anon} compteur=- keyId=- auth=rejet(sans-clé) doublon=non");
            return;
        }

        var status = v.Verify(a.Pxk);
        if (status == PxkStatus.Ok)
        {
            lock (_authLock)
            {
                _lastAuthT = a.T;
                _lastPhoneAuth = new ApkVersionOnlyAccept.AuthMemory(a.Address, a.T, v.LastCounter);
            }
            if (_measureRateSec is not null) Interlocked.Increment(ref _measureAuthCount);

            if (a.ApkVersionRaw is { Length: PxkApkVersion.DataLength } raw
                && v.TryReadApkVersionCode(raw, v.LastCounter, out var apkCode))
            {
                NoteApkVersion(apkCode, "marque OK");
            }
            else if (a.IsScanResponse)
            {
                // Scan response PXK1 authentifiée sans section version → ancienne APK
                // (ne pas ReportLegacy sur annonce principale seule)
                _apkVersionStore.ReportLegacy();
            }

            var dedup = _deduper.ConsiderPayload(a.Pxk, a.T);
            bool dup = dedup == DedupOutcome.DuplicateIgnored;
            _journal.Detailed(LogCategory.Ble,
                $"t_ms={tMs} rssi={a.Rssi} bt={anon} compteur={v.LastCounter} keyId={v.LastKeyIdHex} " +
                $"auth=ok doublon={(dup ? "oui" : "non")}" +
                (a.IsScanResponse ? " scanRsp" : ""));
            if (dup)
            {
                if (_measureRateSec is not null) Interlocked.Increment(ref _measureDupCount);
                RequestUiRefresh();
                return;
            }

            if (_measureRateSec is not null) Interlocked.Increment(ref _measureUniqueCount);
            AcceptSample(a.T, a.Rssi);
            var etat = _engine.Evaluate(a.T).Etat;
            // HÉSITANT = encore dans la zone utile (pas LOIN confirmé) : garder NotifyProche frais.
            if (etat is ProximityState.Proche or ProximityState.Hesitant)
                AuthenticatedProche?.Invoke();
            RequestUiRefresh();
        }
        else if (status is PxkStatus.HorsFenetre or PxkStatus.Rejeu or PxkStatus.HmacInvalide or PxkStatus.AutreCle or PxkStatus.Format)
        {
            _journal.Detailed(LogCategory.Ble,
                $"t_ms={tMs} rssi={a.Rssi} bt={anon} compteur={v.LastCounter} keyId={v.LastKeyIdHex} " +
                $"auth=rejet({v.LastRejectReason}) doublon=non");
            double now = a.T;
            if (now - _lastRejectLogT >= 30)
            {
                _lastRejectLogT = now;
                _journal.Info(LogCategory.Ble, $"annonce PXK1 rejetée : {v.LastRejectReason} (total rejets : {v.Rejects})");
            }
        }
    }

    private void HandleNonPxkFrame(BleAdvertisement a, string anon, long tMs, PxkVerifier v)
    {
        ApkVersionOnlyAccept.AuthMemory? auth;
        lock (_authLock) auth = _lastPhoneAuth;

        long center = auth?.Counter ?? -1;
        var versionResult = ApkVersionOnlyAccept.TryAccept(
            a.IsScanResponse,
            a.Pxk,
            a.ApkVersionRaw,
            a.Address,
            a.T,
            auth,
            raw => center >= 0 && v.TryReadApkVersionNearCounter(raw, center, out var code) ? code : null,
            out var apkCode,
            out var detail);

        if (versionResult == ApkVersionOnlyAccept.Result.Detected)
        {
            NoteApkVersion(apkCode, detail);
            RequestUiRefresh();
            return;
        }

        if (versionResult is ApkVersionOnlyAccept.Result.IgnoredUnknownAddress
            or ApkVersionOnlyAccept.Result.IgnoredInvalidMark)
        {
            _journal.Detailed(LogCategory.Ble, $"version APK reçue : — ({detail})");
            // Pas de rejet PXK1 / pas d'incrément Rejects — ne perturbe pas le moteur
            return;
        }

        // Autres non-PXK1 : journal détaillé enrichi si même adresse que le téléphone
        string lengths = a.ManufacturerSectionLengths is { Length: > 0 } L
            ? " sections=[" + string.Join(',', L) + "]"
            : "";
        bool samePhone = ApkVersionOnlyAccept.IsFresh(auth, a.Address, a.T);
        string extra = samePhone
            ? $" scanRsp={(a.IsScanResponse ? "oui" : "non")}{lengths}"
            : "";
        // Bruit BLE ambiant : en LOIN/PERDU, 1 ligne / 60 s max (garder auth=ok + transitions Info).
        bool farQuiet = LastSnap is { Decision: Decision.Loin } or { Etat: ProximityState.Loin or ProximityState.Perdu };
        if (farQuiet && a.T - _lastNonPxkFarLogT < QuietFarVerboseIntervalSec)
            return;
        if (farQuiet)
            _lastNonPxkFarLogT = a.T;
        _journal.Detailed(LogCategory.Ble,
            $"t_ms={tMs} rssi={a.Rssi} bt={anon} compteur=- keyId=- auth=rejet(non-PXK1) doublon=non{extra}");
    }

    private void NoteApkVersion(int apkCode, string markDetail)
    {
        _apkVersionStore.ReportDetected(apkCode);
        _journal.Detailed(LogCategory.Ble,
            $"version APK reçue : {PxkApkVersion.NameFromCode(apkCode)} ({apkCode}) {markDetail}");
        if (_apkVersionStore.LastDetectionChanged)
        {
            _journal.Info(LogCategory.Ble,
                $"version APK détectée : {PxkApkVersion.NameFromCode(apkCode)} ({apkCode})");
        }
    }

    private void OnScannerStatus(bool ok, string message)
    {
        bool changed = ok != _scannerOk || message != _scannerMsg;
        _scannerOk = ok;
        _scannerMsg = message;
        if (changed)
            _journal.Info(LogCategory.Sys, ok ? "scanner BLE : " + message : "erreur scanner BLE / radio : " + message);
    }
}