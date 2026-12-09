using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using ProximitePC.Ble;
using ProximitePC.Engine;
using ProximitePC.Views;

namespace ProximitePC;

public partial class MainWindow : Window
{
    private static readonly SolidColorBrush GreenBrush = new(Color.FromRgb(0x3D, 0xDC, 0x84));
    private static readonly SolidColorBrush AmberBrush = new(Color.FromRgb(0xFF, 0xB0, 0x20));
    private static readonly SolidColorBrush RedBrush = new(Color.FromRgb(0xFF, 0x5C, 0x5C));
    private static readonly SolidColorBrush GrayBrush = new(Color.FromRgb(0x8E, 0x98, 0xAD));

    private readonly Journal _journal = new();
    private readonly DeviceAnon _deviceAnon = new();
    private readonly BleWatcher _ble = new();
    private readonly SignalSimulator _sim = new();
    private readonly AdvertisementDeduper _deduper = new();
    private readonly ConcurrentDictionary<ulong, double> _devices = new();
    private readonly object _authLock = new();
    private readonly List<string> _logLines = new();
    private readonly DispatcherTimer _timer;
    private const int MaxUiLogLines = 2000;
    private string _journalCategoryFilter = "";

    private ProximitySettings _settings;
    private ProximityEngine _engine;
    private ActionController _controller;
    private volatile PxkVerifier _verifier;

    private double? _lastAuthT;
    private double _lastRejectLogT = double.NegativeInfinity;
    private ProximityState? _lastLoggedEtat;
    private double _lastRateLogT = double.NegativeInfinity;
    private volatile bool _scannerOk = true;
    private string _scannerMsg = "démarrage…";
    private bool _demo;
    private double _demoStart;
    private double _lastDemoSample = double.NegativeInfinity;
    private double _graphSpan = 60;
    private SampleFeed? _calFeed;
    private EngineSnapshot? _lastSnap;

    // Options de ligne de commande (verification visuelle ; n'affecte pas l'instance d'Enzo)
    private string? _capturePath;
    private bool _quitAfterCapture;
    private double _captureDelaySec = 8;
    private UiThemeKind? _captureThemeOverride;
    private bool _captureForceDemo;
    private double? _forceRssi;
    private bool _forcePerdu;
    private double? _measureRateSec;
    private string? _measureOutPath;
    private long _measureAuthCount;
    private long _measureUniqueCount;
    private long _measureDupCount;
    private double _measureStartT = double.NaN;
    private bool _uiRefreshPending;

    public MainWindow()
    {
        InitializeComponent();

        var args = Environment.GetCommandLineArgs();
        for (int i = 1; i < args.Length; i++)
        {
            if (args[i] == "--capture" && i + 1 < args.Length) _capturePath = args[++i];
            else if (args[i] == "--capture-sortie" && i + 1 < args.Length) _capturePath = args[++i];
            else if (args[i] == "--capture-theme" && i + 1 < args.Length)
            {
                var t = args[++i].Trim().ToLowerInvariant();
                _captureThemeOverride = t is "clair" or "light" ? UiThemeKind.Light
                    : t is "systeme" or "system" ? UiThemeKind.System
                    : UiThemeKind.Dark;
                _quitAfterCapture = true;
                // Par défaut : signal réel (BLE). --demo force la démo.
                if (_captureDelaySec >= 8) _captureDelaySec = 20;
            }
            else if (args[i] == "--capture-delay" && i + 1 < args.Length && double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) _captureDelaySec = d;
            else if (args[i] == "--quit-after-capture") _quitAfterCapture = true;
            else if (args[i] == "--data-dir" && i + 1 < args.Length)
                SettingsStore.SetDataDirectoryOverride(args[++i]);
            else if (args[i] == "--force-rssi" && i + 1 < args.Length
                     && double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out var fr))
                _forceRssi = fr;
            else if (args[i] == "--force-perdu") _forcePerdu = true;
            else if (args[i] == "--measure-rate" && i + 1 < args.Length
                     && double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out var mr))
                _measureRateSec = mr;
            else if (args[i] == "--measure-out" && i + 1 < args.Length) _measureOutPath = args[++i];
        }
        if (args.Contains("--demo")) _captureForceDemo = true;

        _settings = SettingsStore.Load();
        _journal.MinimumLevel = _settings.JournalLevel;
        // Capture thème : n'écrit PAS reglages.json (override local uniquement).
        var themeToApply = _captureThemeOverride ?? _settings.Theme;
        ThemeApplier.Apply(themeToApply);
        WindowHelper.ApplyDarkTitleBar(this, themeToApply == UiThemeKind.Dark
            || (themeToApply == UiThemeKind.System && ThemeApplier.IsSystemDark()));
        _engine = new ProximityEngine(_settings);
        _verifier = new PxkVerifier(DpapiKeyStore.Load());
        _controller = new ActionController(new WindowsSystemActions(), msg => _journal.Write(LogLevel.Info, LogCategory.Fsm, msg));
        // Mode réel jamais restauré depuis le disque : toujours simulation au démarrage.

        _journal.LineWritten += line => Dispatcher.BeginInvoke(() => AppendLog(line));
        _ble.Advertisement += OnAdvertisement;
        _ble.StatusChanged += OnScannerStatus;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        FillThresholdBoxes(_settings);
        GraphAutoScaleCheck.IsChecked = _settings.GraphAutoScale;
        ThemeCombo.SelectedIndex = themeToApply switch
        {
            UiThemeKind.Light => 1,
            UiThemeKind.System => 2,
            _ => 0,
        };
        RefreshApkQr();
        RefreshKeyStatus();
        AutoStartCheck.IsChecked = AutoStart.IsEnabled();
        RefreshUpdateUi();
        UpdateModeBadge();
        JournalLevelCombo.SelectedIndex = _settings.JournalLevel == LogLevel.Info ? 0 : 1;
        JournalCategoryCombo.SelectedIndex = 0;
        if (_settings.Loin <= Calibrator.LoinPrudentMax && Math.Abs(_settings.Loin - (-88)) < 0.1)
            _journal.Info(LogCategory.Sys, "seuils prudents actifs : ≤ 2 m = PROCHE, LOIN au-delà ~5 m (entrée/sortie/loin = "
                           + $"{_settings.EntreeProche:0}/{_settings.SortieProche:0}/{_settings.Loin:0} dBm)");

        if (_captureForceDemo || args.Contains("--demo"))
        {
            DemoCheck.IsChecked = true;
            SetDemo(true);
        }

        _journal.Info(LogCategory.Sys, $"ProximitePC {UpdateChecker.CurrentVersion} démarré - MODE SIMULATION (aucune action réelle) - clé d'appairage : " +
                       (_verifier.HasKey ? "présente" : "absente") +
                       $" - journal={LevelLabel(_settings.JournalLevel)} dossier={_journal.DirectoryPath}");
        _journal.Info(LogCategory.Sys, $"réglages : entrée={_settings.EntreeProche:0} sortie={_settings.SortieProche:0} loin={_settings.Loin:0} " +
                       $"fenêtre={_settings.FenetreSec:0.##}s confirm={_settings.ConfirmLoinSec:0.##}/{_settings.ConfirmTendanceSec:0.##}s " +
                       $"perdu={_settings.PerduApresSec:0.##}s pente={_settings.PenteTendance:0.##}");
        if (_settings.FenetreSec > 3.5 || _settings.ConfirmLoinSec > 5.5)
            _journal.Info(LogCategory.Sys, "réactivité : fenetre/confirm chargées depuis reglages.json (" +
                           $"{_settings.FenetreSec:0}/{_settings.ConfirmLoinSec:0} s). « Valeurs par défaut » → 3/5 s.");

        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => Tick();
        Loaded += (_, _) =>
        {
            _timer.Start();
            _ble.Start();
            if (_captureForceDemo)
            {
                DemoCheck.IsChecked = true;
                SetDemo(true);
            }
            if (_measureRateSec is not null)
            {
                _measureStartT = MonoClock.Now;
                _measureAuthCount = 0;
                _journal.Write($"mesure annonces/s démarrée ({_measureRateSec:0} s)…");
                var mt = new DispatcherTimer { Interval = TimeSpan.FromSeconds(_measureRateSec.Value) };
                mt.Tick += (_, _) =>
                {
                    mt.Stop();
                    FinishMeasureRate();
                    if (_quitAfterCapture || _measureOutPath is not null) Close();
                };
                mt.Start();
            }
            if (_capturePath is not null) ScheduleCapture();
        };
        Closing += OnClosing;
    }

    // ------------------------------------------------------------------ BLE

    private void OnAdvertisement(BleAdvertisement a)
    {
        _devices[a.Address] = a.T;
        string anon = _deviceAnon.Hash(a.Address);
        long tMs = (long)(a.T * 1000);

        if (_demo)
        {
            _journal.Detailed(LogCategory.Ble,
                $"t_ms={tMs} rssi={a.Rssi} bt={anon} compteur=- keyId=- auth=ignoré(démo) doublon=non");
            return;
        }

        if (a.Pxk is null)
        {
            _journal.Detailed(LogCategory.Ble,
                $"t_ms={tMs} rssi={a.Rssi} bt={anon} compteur=- keyId=- auth=rejet(non-PXK1) doublon=non");
            return;
        }

        var v = _verifier;
        if (!v.HasKey)
        {
            _journal.Detailed(LogCategory.Ble,
                $"t_ms={tMs} rssi={a.Rssi} bt={anon} compteur=- keyId=- auth=rejet(sans-clé) doublon=non");
            return;
        }

        var status = v.Verify(a.Pxk);
        if (status == PxkStatus.Ok)
        {
            // Toute annonce authentifiée compte pour « signal vu » (PERDU / silence / garde-fous).
            lock (_authLock) _lastAuthT = a.T;
            if (_measureRateSec is not null) Interlocked.Increment(ref _measureAuthCount);

            // Dedoublonnage : advertising + scan response d'un meme evenement (~< 40 ms,
            // meme keyId+compteur) ne reinjectent pas le RSSI dans les filtres / le taux.
            var dedup = _deduper.ConsiderPayload(a.Pxk, a.T);
            bool dup = dedup == DedupOutcome.DuplicateIgnored;
            _journal.Detailed(LogCategory.Ble,
                $"t_ms={tMs} rssi={a.Rssi} bt={anon} compteur={v.LastCounter} keyId={v.LastKeyIdHex} " +
                $"auth=ok doublon={(dup ? "oui" : "non")}" +
                (a.IsScanResponse ? " scanRsp" : ""));
            if (dup)
            {
                if (_measureRateSec is not null) Interlocked.Increment(ref _measureDupCount);
                ScheduleUiRefresh();
                return;
            }

            if (_measureRateSec is not null) Interlocked.Increment(ref _measureUniqueCount);
            AcceptSample(a.T, a.Rssi);
            ScheduleUiRefresh();
        }
        else if (status is PxkStatus.HorsFenetre or PxkStatus.Rejeu or PxkStatus.HmacInvalide or PxkStatus.AutreCle or PxkStatus.Format)
        {
            _journal.Detailed(LogCategory.Ble,
                $"t_ms={tMs} rssi={a.Rssi} bt={anon} compteur={v.LastCounter} keyId={v.LastKeyIdHex} " +
                $"auth=rejet({v.LastRejectReason}) doublon=non");
            // limite le bruit info : au plus une ligne toutes les 30 s
            double now = a.T;
            if (now - _lastRejectLogT >= 30)
            {
                _lastRejectLogT = now;
                _journal.Info(LogCategory.Ble, $"annonce PXK1 rejetée : {v.LastRejectReason} (total rejets : {v.Rejects})");
            }
        }
    }

    private void AcceptSample(double t, double rssi)
    {
        _engine.AddSample(t, rssi);
        var feed = _calFeed;
        if (feed is not null) Dispatcher.BeginInvoke(() => feed.Push(rssi));
    }

    private void ScheduleUiRefresh()
    {
        if (_uiRefreshPending) return;
        _uiRefreshPending = true;
        Dispatcher.BeginInvoke(() =>
        {
            _uiRefreshPending = false;
            Tick();
        }, DispatcherPriority.Render);
    }

    private void FinishMeasureRate()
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

    private void OnScannerStatus(bool ok, string message)
    {
        bool changed = ok != _scannerOk || message != _scannerMsg;
        _scannerOk = ok;
        _scannerMsg = message;
        if (changed)
            _journal.Info(LogCategory.Sys, ok ? "scanner BLE : " + message : "erreur scanner BLE / radio : " + message);
    }

    // ------------------------------------------------------------------ boucle

    private void Tick()
    {
        double now = MonoClock.Now;

        if (_demo && !_forcePerdu && now - _lastDemoSample >= 0.25)
        {
            _lastDemoSample = now;
            double rssi = _forceRssi ?? _sim.Next(now - _demoStart);
            AcceptSample(now, rssi);
            lock (_authLock) _lastAuthT = now;
        }
        else if (_demo && _forcePerdu)
        {
            lock (_authLock) _lastAuthT = null;
        }

        var snap = _engine.Evaluate(now);
        _lastSnap = snap;
        bool authenticated;
        lock (_authLock)
            authenticated = _demo || (_lastAuthT is not null && now - _lastAuthT.Value <= _settings.PerduApresSec);
        bool scannerError = !_demo && !_scannerOk;
        _controller.Process(snap, scannerError: scannerError, authenticated: authenticated);

        _journal.Detailed(LogCategory.Filtre,
            $"t_ms={(long)(now * 1000)} p75={snap.Haut?.ToString("0.0") ?? "–"} p45={snap.Bas?.ToString("0.0") ?? "–"} " +
            $"pente={snap.Pente?.ToString("0.0") ?? "–"} n={snap.AnnoncesFenetre} hampel_rejet={snap.HampelRejects} " +
            $"rssi_brut={snap.Dernier?.ToString("0.0") ?? "–"} decision={snap.Decision}");
        _journal.Detailed(LogCategory.Fsm, _controller.DescribeFsmTick(snap, scannerError, authenticated));
        _journal.Detailed(LogCategory.Graph,
            $"t_ms={(long)(now * 1000)} rssi_brut={snap.Dernier?.ToString("0.0") ?? "–"} " +
            $"rssi_filtre={snap.Haut?.ToString("0.0") ?? "–"} decision={snap.Decision} etat={snap.Etat}");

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

        UpdateUi(snap, now);
        DrawGraph(snap, now);
    }

    private void UpdateUi(EngineSnapshot s, double now)
    {
        double? authAge;
        lock (_authLock) authAge = _lastAuthT is null ? null : now - _lastAuthT.Value;
        bool authenticated = authAge is not null && authAge.Value <= _settings.PerduApresSec;

        (string text, Brush brush) = s.Etat switch
        {
            ProximityState.Proche => ("PROCHE", GreenBrush),
            ProximityState.Hesitant => ("HÉSITANT", AmberBrush),
            ProximityState.Loin => ("LOIN", RedBrush),
            ProximityState.Perdu => ("PERDU", RedBrush),
            _ => ("RECHERCHE", GrayBrush),
        };
        StateText.Text = text;
        StateText.Foreground = brush;
        StateDot.Fill = brush;

        string detail;
        if (!_verifier.HasKey && !_demo)
            detail = "Aucune clé d'appairage : appairez le téléphone (panneau Appairage).";
        else if (s.Haut is null)
            detail = s.Etat == ProximityState.Perdu
                ? $"Plus de signal authentifié depuis {_settings.PerduApresSec:0} s."
                : "En attente d'une annonce authentifiée du téléphone…";
        else
            detail = s.Etat switch
            {
                ProximityState.Proche => "Téléphone à proximité, signal stable.",
                ProximityState.Hesitant => "Signal intermédiaire — ni proche ni loin confirmé.",
                ProximityState.Loin => "Téléphone éloigné — verrouillage si la confirmation aboutit.",
                ProximityState.Perdu => "Plus de signal authentifié.",
                _ => $"Signal {s.Haut:0.0} dBm · {s.AnnoncesFenetre} mesures sur {_settings.FenetreSec:0} s.",
            };
        if (_controller.LastBlockReason is { } why) detail += " · LOIN sans action : " + why;
        DetailText.Text = detail;

        ScannerText.Text = _demo ? "signal de démonstration (Bluetooth ignoré)"
            : _scannerOk ? "scanner BLE : " + _scannerMsg : "scanner BLE en erreur : " + _scannerMsg;
        ScannerText.Foreground = _demo || _scannerOk ? GrayBrush : RedBrush;

        var inv = CultureInfo.InvariantCulture;
        StSignal.Text = s.Dernier is null ? "–" : $"{s.Dernier:0} dBm";
        if (s.EcartType is null || s.AnnoncesFenetre < 3)
            StStability.Text = s.Haut is null ? "–" : "en cours";
        else if (s.EcartType <= 3)
            StStability.Text = "stable";
        else if (s.EcartType <= 6)
            StStability.Text = "variable";
        else
            StStability.Text = "instable";
        if (s.Etat is ProximityState.Perdu or ProximityState.Recherche || !s.SousLoin)
            StLockCountdown.Text = "–";
        else
        {
            double left = Math.Max(0, s.ConfirmRequis - s.ConfirmEcoule);
            StLockCountdown.Text = left <= 0.05 ? "imminent" : $"{left:0.0} s";
        }

        StRate.Text = s.AnnoncesParSec.ToString("0.0", inv);
        StLast.Text = s.Dernier is null ? "–" : $"{s.Dernier:0} dBm";
        StMinMax.Text = s.Min is null ? "–" : $"{s.Min:0} / {s.Max:0}";
        StMean.Text = s.Moyenne is null ? "–" : $"{s.Moyenne:0.0} ± {s.EcartType ?? 0:0.0}";
        StSlope.Text = s.Pente is null ? "–" : $"{s.Pente:+0.0;-0.0;0.0} dB/s";
        StConfirm.Text = s.SousLoin ? $"{s.ConfirmEcoule:0.0} / {s.ConfirmRequis:0} s" + (s.TendanceDescendante ? " ↓" : "") : "–";
        StAuth.Text = authenticated ? "oui" : "non";
        StAuth.ClearValue(TextBlock.ForegroundProperty);
        AuthIcon.Fill = authenticated ? GreenBrush : GrayBrush;
        StSource.Text = _demo ? "démo (simulé)" : authenticated ? "BLE chiffré PXK1" : "–";
        StSilence.Text = s.SilenceSec is null ? "–" : $"{s.SilenceSec:0.0} s";
        StRejects.Text = _verifier.Rejects.ToString();
        StDevices.Text = _devices.Count(kv => now - kv.Value <= 10).ToString();
        StTotal.Text = s.Total.ToString();
    }

    private void DrawGraph(EngineSnapshot s, double now)
    {
        string? msg = null;
        if (s.Echantillons == 0)
        {
            msg = !_demo && !_verifier.HasKey ? "Aucune clé d'appairage - appairez le téléphone (panneau de droite)."
                : !_demo && !_scannerOk ? "Scanner Bluetooth en erreur : " + _scannerMsg
                : "En attente d'annonces authentifiées du téléphone…";
        }
        GraphRenderer.Draw(GraphCanvas, new GraphData(
            now, _graphSpan, _engine.GetSeries(now, _graphSpan + 1), _engine.GetHistory(now, _graphSpan + 1),
            _settings, msg, AutoScale: _settings.GraphAutoScale,
            ShowRaw: GraphShowRawCheck.IsChecked == true,
            ShowOutliers: GraphShowOutliersCheck.IsChecked == true));
    }

    private void GraphAutoScale_Click(object sender, RoutedEventArgs e)
    {
        _settings.GraphAutoScale = GraphAutoScaleCheck.IsChecked == true;
        try { SettingsStore.Save(_settings); } catch { /* optionnel */ }
        if (_lastSnap is not null) DrawGraph(_lastSnap, MonoClock.Now);
    }

    private void GraphSeries_Click(object sender, RoutedEventArgs e)
    {
        if (_lastSnap is not null) DrawGraph(_lastSnap, MonoClock.Now);
    }

    private void ThemeCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (ThemeCombo.SelectedItem is not ComboBoxItem item) return;
        var kind = ParseThemeTag(item.Tag as string);
        var old = _settings.Theme;
        ApplyTheme(kind, persist: _captureThemeOverride is null);
        _journal.Info(LogCategory.Ui, $"thème : {old} → {kind}");
    }

    private static UiThemeKind ParseThemeTag(string? tag) => tag switch
    {
        "Light" => UiThemeKind.Light,
        "System" => UiThemeKind.System,
        _ => UiThemeKind.Dark,
    };

    private void ApplyTheme(UiThemeKind kind, bool persist)
    {
        if (persist) _settings.Theme = kind;
        ThemeApplier.Apply(kind);
        if (persist)
        {
            try { SettingsStore.Save(_settings); } catch { /* optionnel */ }
        }
        bool wantDark = kind == UiThemeKind.Dark || (kind == UiThemeKind.System && ThemeApplier.IsSystemDark());
        WindowHelper.ApplyDarkTitleBar(this, wantDark);
        if (_lastSnap is not null) DrawGraph(_lastSnap, MonoClock.Now);
    }

    private void GraphCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_lastSnap is not null) DrawGraph(_lastSnap, MonoClock.Now);
    }

    private void SpanButton_Click(object sender, RoutedEventArgs e)
    {
        _graphSpan = _graphSpan switch { 30 => 60, 60 => 120, _ => 30 };
        SpanButton.Content = $"Fenêtre : {_graphSpan:0} s";
        if (_lastSnap is not null) DrawGraph(_lastSnap, MonoClock.Now);
    }

    private void AppendLog(string line)
    {
        _logLines.Add(line);
        while (_logLines.Count > MaxUiLogLines) _logLines.RemoveAt(0);
        RefreshLogView(scrollToEnd: JournalAutoscrollCheck.IsChecked == true);
    }

    private void RefreshLogView(bool scrollToEnd)
    {
        IEnumerable<string> lines = _logLines;
        if (!string.IsNullOrEmpty(_journalCategoryFilter))
            lines = _logLines.Where(l => l.Contains($"[{_journalCategoryFilter}]", StringComparison.OrdinalIgnoreCase));
        LogText.Text = string.Join(Environment.NewLine, lines);
        if (scrollToEnd)
            LogScroll.ScrollToEnd();
    }

    private static string LevelLabel(LogLevel level) =>
        level == LogLevel.Info ? "Info" : "Détaillé";

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        string msg = e.Mode switch
        {
            PowerModes.Suspend => "veille système (suspend)",
            PowerModes.Resume => "reprise après veille",
            PowerModes.StatusChange => "changement d'alimentation",
            _ => "power=" + e.Mode,
        };
        _journal.Info(LogCategory.Sys, "alimentation / Bluetooth host : " + msg);
    }

    // ------------------------------------------------------------------ mode reel / demo

    private void RealModeToggle_Click(object sender, RoutedEventArgs e)
    {
        if (RealModeToggle.IsChecked == true)
        {
            if (_demo)
            {
                MessageBox.Show(this, "Le mode réel est interdit avec le signal de démonstration.", "ProximitePC",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                RealModeToggle.IsChecked = false;
                return;
            }
            if (!_verifier.HasKey)
            {
                MessageBox.Show(this, "Appairez d'abord le téléphone : sans clé, aucun signal authentifié n'est possible.",
                    "ProximitePC", MessageBoxButton.OK, MessageBoxImage.Warning);
                RealModeToggle.IsChecked = false;
                return;
            }
            var r = MessageBox.Show(this,
                "Activer le MODE RÉEL ?\n\n" +
                "• Quand le téléphone est LOIN (confirmé) : la session Windows est VERROUILLÉE et l'écran éteint.\n" +
                "• Au retour (PROCHE) : écran rallumé, veille bloquée. Le déverrouillage reste Windows Hello.\n" +
                "• Aucun verrouillage tant que le téléphone n'a pas été vu PROCHE, s'il est PERDU, ou si le scanner est en erreur.\n\n" +
                "Le mode réel n'est jamais conservé : au prochain lancement, simulation.",
                "Confirmer le mode réel", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (r != MessageBoxResult.Yes)
            {
                RealModeToggle.IsChecked = false;
                return;
            }
            _controller.SetRealMode(true);
            _journal.Info(LogCategory.Ui, "interrupteur mode : simulation → réel (confirmé)");
        }
        else
        {
            _controller.SetRealMode(false);
            _journal.Info(LogCategory.Ui, "interrupteur mode : réel → simulation");
        }
        UpdateModeBadge();
    }

    private void UpdateModeBadge()
    {
        bool real = _controller.RealMode;
        RealModeToggle.IsChecked = real;
        RealModeToggle.Content = "Mode réel (verrouille le PC)";
        SimulationBadge.Visibility = real ? Visibility.Collapsed : Visibility.Visible;
    }

    private void DemoCheck_Click(object sender, RoutedEventArgs e) => SetDemo(DemoCheck.IsChecked == true);

    private void SetDemo(bool on)
    {
        if (on == _demo) return;
        if (on && _controller.RealMode)
        {
            _controller.SetRealMode(false);
            UpdateModeBadge();
        }
        _demo = on;
        RealModeToggle.IsEnabled = !on;
        _engine.Reset();
        _controller = RecreateController();
        _demoStart = MonoClock.Now;
        _journal.Info(LogCategory.Ui, on
            ? "signal de démonstration ACTIVÉ (aucune annonce Bluetooth prise en compte)"
            : "signal de démonstration désactivé");
    }

    private ActionController RecreateController()
    {
        _controller.Shutdown();
        var c = new ActionController(new WindowsSystemActions(), msg => _journal.Write(LogLevel.Info, LogCategory.Fsm, msg));
        return c;
    }

    // ------------------------------------------------------------------ seuils

    private void FillThresholdBoxes(ProximitySettings s)
    {
        string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        TbEntree.Text = F(s.EntreeProche);
        TbSortie.Text = F(s.SortieProche);
        TbLoin.Text = F(s.Loin);
        TbConfirmLoin.Text = F(s.ConfirmLoinSec);
        TbConfirmTend.Text = F(s.ConfirmTendanceSec);
        TbFenetre.Text = F(s.FenetreSec);
        TbPerdu.Text = F(s.PerduApresSec);
        TbPente.Text = F(s.PenteTendance);
    }

    private static bool TryNum(string text, out double value) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private void ApplyThresholds_Click(object sender, RoutedEventArgs e)
    {
        var c = _settings.Clone();
        var fields = new (string Name, string Text, Action<double> Set)[]
        {
            ("Seuil proche", TbEntree.Text, v => c.EntreeProche = v),
            ("Seuil de sortie", TbSortie.Text, v => c.SortieProche = v),
            ("Seuil loin", TbLoin.Text, v => c.Loin = v),
            ("Confirmation LOIN", TbConfirmLoin.Text, v => c.ConfirmLoinSec = v),
            ("Confirmation tendance", TbConfirmTend.Text, v => c.ConfirmTendanceSec = v),
            ("Fenêtre d'estimation", TbFenetre.Text, v => c.FenetreSec = v),
            ("Considéré perdu après", TbPerdu.Text, v => c.PerduApresSec = v),
            ("Pente de tendance", TbPente.Text, v => c.PenteTendance = v),
        };
        foreach (var f in fields)
        {
            if (!TryNum(f.Text, out var v))
            {
                ShowThresholdMsg($"{f.Name} : nombre invalide.");
                return;
            }
            f.Set(v);
        }
        var err = c.Validate();
        if (err is not null)
        {
            ShowThresholdMsg(err);
            return;
        }
        SetSettings(c, "seuils appliqués");
        ShowThresholdMsg(null);
    }

    private void ResetThresholds_Click(object sender, RoutedEventArgs e)
    {
        var d = new ProximitySettings
        {
            ApkUrl = _settings.ApkUrl,
            GithubOwner = _settings.GithubOwner,
            GithubRepo = _settings.GithubRepo,
            Theme = _settings.Theme,
            GraphAutoScale = _settings.GraphAutoScale,
            JournalLevel = _settings.JournalLevel,
        };
        SetSettings(d, "seuils remis par défaut");
        ShowThresholdMsg(null);
    }

    private void SetSettings(ProximitySettings s, string logText)
    {
        var old = _settings;
        _settings = s;
        _engine.UpdateSettings(s);
        FillThresholdBoxes(s);
        try { SettingsStore.Save(s); }
        catch (Exception ex) { _journal.Exception("échec d'enregistrement des réglages", ex); }
        _journal.Info(LogCategory.Ui,
            $"{logText} : entrée {old.EntreeProche:0.##}→{s.EntreeProche:0.##}, sortie {old.SortieProche:0.##}→{s.SortieProche:0.##}, " +
            $"loin {old.Loin:0.##}→{s.Loin:0.##} dBm, confirm {old.ConfirmLoinSec:0.##}→{s.ConfirmLoinSec:0.##}/" +
            $"{old.ConfirmTendanceSec:0.##}→{s.ConfirmTendanceSec:0.##} s, fenêtre {old.FenetreSec:0.##}→{s.FenetreSec:0.##} s, " +
            $"perdu {old.PerduApresSec:0.##}→{s.PerduApresSec:0.##} s, pente {old.PenteTendance:0.##}→{s.PenteTendance:0.##} dB/s");
    }

    private void ShowThresholdMsg(string? msg)
    {
        ThresholdMsg.Text = msg ?? "";
        ThresholdMsg.Visibility = msg is null ? Visibility.Collapsed : Visibility.Visible;
    }

    // ------------------------------------------------------------------ calibrage

    private void Calibrate_Click(object sender, RoutedEventArgs e)
    {
        if (_demo)
        {
            MessageBox.Show(this, "Désactivez le signal de démonstration : le calibrage exige le vrai signal du téléphone.",
                "Calibrage", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!_verifier.HasKey)
        {
            MessageBox.Show(this, "Appairez d'abord le téléphone : le calibrage utilise uniquement le signal authentifié.",
                "Calibrage", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _controller.Suspended = true; // aucune action pendant l'assistant (2 m = LOIN)
        var feed = new SampleFeed();
        _calFeed = feed;
        _journal.Info(LogCategory.Ui, "assistant de calibrage ouvert (actions suspendues)");
        var win = new CalibrationWindow(_settings.Clone(), feed,
            msg => _journal.Info(LogCategory.Ui, msg)) { Owner = this };
        bool? ok = win.ShowDialog();
        _calFeed = null;
        _controller.Suspended = false;

        if (ok == true && win.Result is { } result)
        {
            var s = result.Proposed;
            s.ApkUrl = _settings.ApkUrl;
            s.GithubOwner = _settings.GithubOwner;
            s.GithubRepo = _settings.GithubRepo;
            SetSettings(s, "calibrage appliqué");
        }
        else
        {
            _journal.Info(LogCategory.Ui, "assistant de calibrage fermé sans application");
        }
    }

    // ------------------------------------------------------------------ appairage / APK

    private void RefreshKeyStatus()
    {
        KeyStatus.Text = _verifier.HasKey
            ? "Clé d'appairage : présente (chiffrée DPAPI)"
            : "Clé d'appairage : ABSENTE - appairez le téléphone";
        KeyStatus.Foreground = _verifier.HasKey ? GreenBrush : AmberBrush;
    }

    private void Pair_Click(object sender, RoutedEventArgs e)
    {
        if (DpapiKeyStore.Exists())
        {
            var r = MessageBox.Show(this,
                "Une clé d'appairage existe déjà.\n\nEn générer une nouvelle REMPLACE l'ancienne : le téléphone actuellement appairé " +
                "ne sera plus reconnu tant que vous n'aurez pas scanné le nouveau QR.\n\nContinuer ?",
                "Remplacer la clé d'appairage", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (r != MessageBoxResult.Yes) return;
        }

        byte[] key = DpapiKeyStore.GenerateKey();
        try
        {
            DpapiKeyStore.Save(key);
        }
        catch (Exception ex)
        {
            Array.Clear(key);
            MessageBox.Show(this, "Impossible d'enregistrer la clé : " + ex.Message, "ProximitePC",
                MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        _verifier = new PxkVerifier(key);
        _engine.Reset();
        lock (_authLock) _lastAuthT = null;
        RefreshKeyStatus();
        string keyId = Convert.ToHexString(PxkVerifier.ComputeKeyId(key)).ToLowerInvariant();
        _journal.Info(LogCategory.Ui, $"nouvelle clé d'appairage générée et enregistrée (DPAPI) ; clé présente keyId={keyId} ; QR affiché");

        var win = new PairingWindow(key, () =>
        {
            lock (_authLock) return _lastAuthT is not null && MonoClock.Now - _lastAuthT.Value <= 8;
        }) { Owner = this };
        win.ShowDialog();
        Array.Clear(key);
        _journal.Info(LogCategory.Ui, "fenêtre d'appairage fermée (QR masqué) ; clé présente");
    }

    private void RefreshUpdateUi()
    {
        var majOk = UpdateConfig.IsConfigured(_settings);
        UpdateButton.IsEnabled = true; // toujours cliquable : guide vers la config si besoin
        UpdateButton.ToolTip = majOk
            ? "Interroge la dernière release GitHub (une seule requête HTTPS)."
            : "Compte GitHub non configuré — cliquer pour renseigner le compte.";
        VersionText.Text = $"ProximitePC {UpdateChecker.CurrentVersion} · mises à jour : " +
                           (majOk
                               ? $"{UpdateConfig.EffectiveOwner(_settings)}/{UpdateConfig.EffectiveRepo(_settings)}"
                               : "Compte GitHub non configuré");
    }

    private void RefreshApkQr()
    {
        var configured = UpdateConfig.IsConfigured(_settings);
        if (UpdateConfig.NeedsApkUrlMigration(_settings.ApkUrl))
            _settings.SyncApkUrlFromGithub();

        GithubMissingText.Visibility = configured ? Visibility.Collapsed : Visibility.Visible;
        GithubOwnerPanel.Visibility = configured ? Visibility.Collapsed : Visibility.Visible;
        GithubOwnerBox.Text = _settings.GithubOwner;
        ApkScanHint.Visibility = configured ? Visibility.Visible : Visibility.Collapsed;
        ApkLinkText.Visibility = configured ? Visibility.Visible : Visibility.Collapsed;
        ApkQrBorder.Visibility = configured ? Visibility.Visible : Visibility.Collapsed;

        ApkUrlBox.Text = _settings.ApkUrl;
        if (!configured || string.IsNullOrWhiteSpace(_settings.ApkUrl))
        {
            ApkQr.Source = null;
            return;
        }
        try { ApkQr.Source = QrImage.Create(_settings.ApkUrl, 6, 2); }
        catch { ApkQr.Source = null; }
    }

    private void GithubOwner_Click(object sender, RoutedEventArgs e)
    {
        var owner = GithubOwnerBox.Text.Trim();
        if (owner.Contains('/') || owner.Contains('\\') || owner.Contains(':') || owner.Contains(' '))
        {
            MessageBox.Show(this, "Indiquez uniquement le nom du compte GitHub (sans URL ni dépôt).",
                "ProximitePC", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (string.IsNullOrEmpty(owner))
        {
            MessageBox.Show(this, "Compte GitHub non configuré : saisissez le nom du compte.",
                "ProximitePC", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var s = _settings.Clone();
        s.GithubOwner = owner;
        if (string.IsNullOrWhiteSpace(s.GithubRepo))
            s.GithubRepo = UpdateConfig.GITHUB_REPO;
        s.SyncApkUrlFromGithub();
        _settings = s;
        try { SettingsStore.Save(s); } catch { /* non bloquant */ }
        RefreshApkQr();
        RefreshUpdateUi();
        _journal.Write("compte GitHub enregistré pour les Releases (APK / mises à jour)");
    }

    private void ApkUrl_Click(object sender, RoutedEventArgs e)
    {
        var url = ApkUrlBox.Text.Trim();
        if (!UpdateConfig.IsAllowedUpdateUrl(url))
        {
            MessageBox.Show(this,
                "URL invalide : HTTPS vers github.com / objects.githubusercontent.com / release-assets.githubusercontent.com requis.",
                "ProximitePC", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var s = _settings.Clone();
        s.ApkUrl = url;
        _settings = s;
        try { SettingsStore.Save(s); } catch { /* non bloquant */ }
        RefreshApkQr();
        _journal.Write("URL de téléchargement de l'APK mise à jour");
    }

    private void ApkUrlDefault_Click(object sender, RoutedEventArgs e)
    {
        if (!UpdateConfig.IsConfigured(_settings))
        {
            MessageBox.Show(this, "Compte GitHub non configuré.", "ProximitePC",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        ApkUrlBox.Text = UpdateConfig.DefaultApkUrl(_settings);
        ApkUrl_Click(sender, e);
    }

    private void ApkLink_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (!UpdateConfig.IsConfigured(_settings))
        {
            MessageBox.Show(this, "Compte GitHub non configuré.", "ProximitePC",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var url = string.IsNullOrWhiteSpace(ApkUrlBox.Text) ? _settings.ApkUrl : ApkUrlBox.Text.Trim();
        if (!UpdateConfig.IsAllowedUpdateUrl(url))
        {
            MessageBox.Show(this, "Lien APK invalide (hôte GitHub HTTPS requis).", "ProximitePC",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Impossible d'ouvrir le navigateur : " + ex.Message, "ProximitePC",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ------------------------------------------------------------------ application

    private void AutoStart_Click(object sender, RoutedEventArgs e)
    {
        bool want = AutoStartCheck.IsChecked == true;
        try
        {
            AutoStart.Set(want);
            _journal.Info(LogCategory.Ui, want ? "démarrage automatique activé (HKCU\\Run)" : "démarrage automatique désactivé");
        }
        catch (Exception ex)
        {
            AutoStartCheck.IsChecked = AutoStart.IsEnabled();
            _journal.Exception("démarrage automatique", ex);
            MessageBox.Show(this, "Impossible de modifier le démarrage automatique : " + ex.Message, "ProximitePC",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (!UpdateConfig.IsConfigured(_settings))
        {
            MessageBox.Show(this,
                "Compte GitHub non configuré. Renseignez le compte dans la section Application Android, puis réessayez.",
                "Mises à jour", MessageBoxButton.OK, MessageBoxImage.Information);
            GithubOwnerPanel.Visibility = Visibility.Visible;
            GithubMissingText.Visibility = Visibility.Visible;
            GithubOwnerBox.Focus();
            return;
        }
        UpdateButton.IsEnabled = false;
        try
        {
            var info = await UpdateChecker.CheckAsync(_settings);
            if (!info.Available)
            {
                MessageBox.Show(this, $"Vous avez la dernière version ({info.CurrentVersion}).", "Mises à jour",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                var r = MessageBox.Show(this,
                    $"Version {info.LatestVersion} disponible (actuelle : {info.CurrentVersion}).\n\nOuvrir la page de téléchargement ? Rien ne sera installé automatiquement.",
                    "Mise à jour disponible", MessageBoxButton.YesNo, MessageBoxImage.Question);
                var url = info.DownloadUrl ?? info.ReleaseUrl;
                if (r == MessageBoxResult.Yes && url is not null)
                {
                    if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("URL de téléchargement non HTTPS.");
                    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                }
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Vérification impossible : " + ex.Message, "Mises à jour", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            UpdateButton.IsEnabled = UpdateConfig.IsConfigured(_settings);
        }
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_journal.DirectoryPath);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + _journal.DirectoryPath + "\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Impossible d'ouvrir le dossier des journaux : " + ex.Message, "ProximitePC",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ExportCsv_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = _journal.ExportCsv();
            _journal.Info(LogCategory.Ui, "export CSV journal : " + Path.GetFileName(path));
            MessageBox.Show(this, "CSV journal exporté :\n" + path, "ProximitePC", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            _journal.Exception("export CSV journal", ex);
            MessageBox.Show(this, "Export impossible : " + ex.Message, "ProximitePC", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ExportGraphCsv_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            double now = MonoClock.Now;
            var raw = _engine.GetSeries(now, _graphSpan + 1);
            var hist = _engine.GetHistory(now, _graphSpan + 1);
            var decision = _lastSnap?.Decision ?? _engine.CurrentDecision;
            var path = Path.Combine(_journal.DirectoryPath,
                $"graphe-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
            Journal.ExportGraphCsv(path, now, raw, hist, decision);
            foreach (var p in raw)
            {
                _journal.Detailed(LogCategory.Graph,
                    $"export t_ms={(long)(p.T * 1000)} rssi_brut={p.Rssi:0.0} outlier={(p.Outlier ? "oui" : "non")} decision={decision}");
            }
            _journal.Info(LogCategory.Ui, "export CSV graphe : " + Path.GetFileName(path) + $" ({raw.Length} points)");
            MessageBox.Show(this, "CSV graphe exporté :\n" + path, "ProximitePC", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            _journal.Exception("export CSV graphe", ex);
            MessageBox.Show(this, "Export graphe impossible : " + ex.Message, "ProximitePC", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void JournalLevel_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        var old = _settings.JournalLevel;
        var level = JournalLevelCombo.SelectedIndex == 0 ? LogLevel.Info : LogLevel.Detailed;
        _journal.MinimumLevel = level;
        var s = _settings.Clone();
        s.JournalLevel = level;
        s.JournalLevelUserChosen = true;
        _settings = s;
        try { SettingsStore.Save(s); } catch { /* optionnel */ }
        _journal.Info(LogCategory.Ui, $"niveau de journal : {LevelLabel(old)} → {LevelLabel(level)}");
    }

    private void JournalCategory_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (JournalCategoryCombo.SelectedItem is ComboBoxItem item)
            _journalCategoryFilter = item.Tag as string ?? "";
        else
            _journalCategoryFilter = "";
        RefreshLogView(scrollToEnd: JournalAutoscrollCheck.IsChecked == true);
        _journal.Info(LogCategory.Ui, "filtre catégorie journal : " +
            (string.IsNullOrEmpty(_journalCategoryFilter) ? "toutes" : _journalCategoryFilter));
    }

    // ------------------------------------------------------------------ capture (verification visuelle)

    private void ScheduleCapture()
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(_captureDelaySec) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            try
            {
                if (WindowHelper.TryCaptureWindowPng(this, _capturePath!))
                    _journal.Write("capture fenêtre enregistrée : " + Path.GetFileName(_capturePath));
                else
                    _journal.Write("capture fenêtre échouée (PrintWindow)");
            }
            catch (Exception ex)
            {
                _journal.Write("capture échouée : " + ex.GetType().Name);
            }
            if (_quitAfterCapture) Close();
        };
        t.Start();
    }

    // ------------------------------------------------------------------ fermeture

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _timer.Stop();
        try { SystemEvents.PowerModeChanged -= OnPowerModeChanged; } catch { /* optionnel */ }
        _ble.Dispose();
        _controller.Shutdown();
        _journal.Info(LogCategory.Sys, "ProximitePC arrêté");
        _journal.Flush(TimeSpan.FromSeconds(2));
        _journal.Dispose();
    }
}
