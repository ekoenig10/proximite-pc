using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using ProximitePC.Ble;
using ProximitePC.Engine;
using ProximitePC.Services;
using ProximitePC.Services.Deverrouillage;
using ProximitePC.ViewModels;
using ProximitePC.Views;

namespace ProximitePC;

public partial class MainWindow : Window
{
    private readonly Journal _journal = new();
    private readonly JournalUiService _journalUi = new();
    private readonly BleWatcher _bleWatcher = new();
    private readonly ProximityRuntime _runtime;
    private readonly DeverrouillageHost _deverrouillage;
    private readonly DeverrouillageStatusService _deverrouillageStatus;
    private readonly DeverrouillagePackageService _deverrouillagePackage;
    private readonly IPasswordConsentSealer _passwordSealer;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _deverrouillageRefreshTimer;
    private AutoUpdater? _autoUpdater;
    private LiveUpdateHost? _updateHost;
    private DispatcherTimer? _autoUpdateTimer;
    private DateTime? _lastUpdateCheckUtc;
    private int? _latestApkCode;
    private string? _latestApkName;
    private bool _latestApkVerified;
    private bool _apkCheckInFlight;

    private ProximitySettings _settings;
    private volatile PxkVerifier _verifier;

    private double _graphSpan = 60;
    private SampleFeed? _calFeed;

    private string? _capturePath;
    private bool _quitAfterCapture;
    private double _captureDelaySec = 8;
    private UiThemeKind? _captureThemeOverride;
    private bool _captureForceDemo;
    private double? _runtimeForceRssiAfterInit;
    private bool _runtimeForcePerduAfterInit;
    private double? _measureRateAfterInit;
    private string? _measureOutAfterInit;

    private readonly AppExitGate _exitGate = new();
    private TrayIconService? _tray;
    private bool _startHiddenInTray;
    private bool _sessionEnding;
    private CancellationTokenSource? _showSignalCts;
    private bool _settingsPanelActionWasRequise;
    private bool _settingsPanelAutoExpandSuppressed;

    public MainWindow()
    {
        InitializeComponent();

        ParseCommandLine();
        _settings = SettingsStore.Load();
        _journal.MinimumLevel = _settings.JournalLevel;
        var themeToApply = _captureThemeOverride ?? _settings.Theme;
        ThemeApplier.Apply(themeToApply);
        WindowHelper.ApplyDarkTitleBar(this, themeToApply == UiThemeKind.Dark
            || (themeToApply == UiThemeKind.System && ThemeApplier.IsSystemDark()));
        _verifier = new PxkVerifier(DpapiKeyStore.Load());
        _runtime = new ProximityRuntime(_bleWatcher, _journal, _settings, _verifier);
        // Mode réel persisté : appliqué au démarrage si clé présente (sinon impossible).
        if (_settings.ModeReel && _verifier.HasKey)
            _runtime.Controller.SetRealMode(true);
        _deverrouillage = new DeverrouillageHost(_journal);
        var fs = new RealFileSystemProbe();
        _deverrouillageStatus = new DeverrouillageStatusService(fs, new RealRegistryProbe());
        _deverrouillagePackage = new DeverrouillagePackageService(new ShellExecuteElevatedLauncher(), fs);
        _passwordSealer = new ConsentSealer();
        if (_runtimeForceRssiAfterInit is not null) _runtime.ForceRssi = _runtimeForceRssiAfterInit;
        if (_runtimeForcePerduAfterInit) _runtime.ForcePerdu = true;
        if (_measureRateAfterInit is not null) _runtime.MeasureRateSec = _measureRateAfterInit;
        if (_measureOutAfterInit is not null) _runtime.MeasureOutPath = _measureOutAfterInit;

        _journal.LineWritten += line => Dispatcher.BeginInvoke(() => AppendLog(line));
        _runtime.SampleAcceptedForCalibration += rssi =>
            Dispatcher.BeginInvoke(() => _calFeed?.Push(rssi));
        _runtime.UiRefreshRequested += () => Dispatcher.BeginInvoke(() =>
        {
            _runtime.ClearUiRefreshPending();
            Tick();
        }, DispatcherPriority.Render);
        _runtime.AuthenticatedProche += () => _deverrouillage.NotifyProcheFrais();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;

        MainWindowUiBinder.ApplyThresholdForm(SettingsUiService.Format(_settings),
            TbEntree, TbSortie, TbLoin, TbConfirmLoin, TbConfirmTend, TbFenetre, TbPerdu, TbPente);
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
        AutoUpdateCheck.IsChecked = _settings.AutoUpdate;
        DeverrouillageCheck.IsChecked = _settings.DeverrouillageAutomatiqueExperimental;
        _deverrouillage.StartSessionWatch();
        _deverrouillage.ApplySettings(_settings);
        DeverrouillageStatusText.Text = _deverrouillage.Status;
        RefreshDeverrouillageUi();
        _deverrouillageRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _deverrouillageRefreshTimer.Tick += (_, _) => RefreshDeverrouillageUi();
        _deverrouillageRefreshTimer.Start();
        InitAutoUpdater();
        ApplyUpdatePanel();
        ApplyApkVersionPanel();
        JournalLevelCombo.SelectedIndex = _settings.JournalLevel == LogLevel.Info ? 0 : 1;
        JournalCategoryCombo.SelectedIndex = 0;
        if (_settings.Loin <= Calibrator.LoinPrudentMax && Math.Abs(_settings.Loin - (-88)) < 0.1)
            _journal.Info(LogCategory.Sys, "seuils prudents actifs : ≤ 2 m = PROCHE, LOIN au-delà ~5 m (entrée/sortie/loin = "
                           + $"{_settings.EntreeProche:0}/{_settings.SortieProche:0}/{_settings.Loin:0} dBm)");

        var args = Environment.GetCommandLineArgs();
        if (_captureForceDemo || args.Contains("--demo"))
        {
            DemoCheck.IsChecked = true;
            SetDemo(true);
        }

        string modeBoot = _runtime.Controller.RealMode
            ? "MODE RÉEL (verrouille la session)"
            : "MODE SIMULATION (aucune action réelle)";
        _journal.Info(LogCategory.Sys, $"ProximitePC {UpdateChecker.CurrentVersion} démarré - {modeBoot} - clé d'appairage : " +
                       (_verifier.HasKey ? "présente" : "absente") +
                       $" - ModeReel={_settings.ModeReel} - journal={SettingsUiService.LevelLabel(_settings.JournalLevel)} dossier={_journal.DirectoryPath}");
        if (_settings.ModeReel && !_verifier.HasKey)
            _journal.Info(LogCategory.Sys, "mode réel demandé mais clé absente : simulation jusqu'à l'appairage");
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
            _runtime.StartBle();
            if (_captureForceDemo)
            {
                DemoCheck.IsChecked = true;
                SetDemo(true);
            }
            if (_runtime.MeasureRateSec is not null)
            {
                _runtime.StartMeasureRate();
                var mt = new DispatcherTimer { Interval = TimeSpan.FromSeconds(_runtime.MeasureRateSec.Value) };
                mt.Tick += (_, _) =>
                {
                    mt.Stop();
                    _runtime.FinishMeasureRate();
                    if (_quitAfterCapture || _runtime.MeasureOutPath is not null) Close();
                };
                mt.Start();
            }
            if (_capturePath is not null) ScheduleCapture();
            // Accusé --apres-maj : écrit dans App.OnStartup avant le mutex (plus ici).
            ScheduleAutoUpdateLoop();
            _ = RefreshApkLatestAsync();
            if (_startHiddenInTray)
                HideToTray(showBalloon: true);
        };
        Closing += OnClosing;
        StateChanged += OnWindowStateChanged;
        Application.Current.SessionEnding += OnApplicationSessionEnding;
        InitTray();
        StartShowSignalWatch();
        ApplyRealModeUi();
    }

    private void ParseCommandLine()
    {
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
                if (_captureDelaySec >= 8) _captureDelaySec = 20;
            }
            else if (args[i] == "--capture-delay" && i + 1 < args.Length && double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) _captureDelaySec = d;
            else if (args[i] == "--quit-after-capture") _quitAfterCapture = true;
            else if (args[i] == "--data-dir" && i + 1 < args.Length)
                SettingsStore.SetDataDirectoryOverride(args[++i]);
            else if (args[i] == "--force-rssi" && i + 1 < args.Length
                     && double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out var fr))
                _runtimeForceRssiAfterInit = fr;
            else if (args[i] == "--force-perdu") _runtimeForcePerduAfterInit = true;
            else if (args[i] == "--measure-rate" && i + 1 < args.Length
                     && double.TryParse(args[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out var mr))
                _measureRateAfterInit = mr;
            else if (args[i] == "--measure-out" && i + 1 < args.Length) _measureOutAfterInit = args[++i];
            else if (args[i] == AutoUpdater.AckArgument) { if (i + 1 < args.Length) i++; }
            else if (args[i] is "--tray" or "--minimise" or "--minimize") _startHiddenInTray = true;
        }
        if (args.Contains("--demo")) _captureForceDemo = true;
    }

    private void InitAutoUpdater()
    {
        _updateHost = new LiveUpdateHost(
            () => _runtime.Controller.RealMode,
            () => Dispatcher.BeginInvoke(RequestExit));
        _autoUpdater = new AutoUpdater(
            new LiveUpdateGateway(),
            _updateHost,
            _settings,
            msg => Dispatcher.BeginInvoke(() =>
            {
                MessageBox.Show(this, msg, "Mises à jour", MessageBoxButton.OK, MessageBoxImage.Information);
                ApplyUpdatePanel();
            }),
            msg => _journal.Info(LogCategory.Sys, msg));
    }

    private void ScheduleAutoUpdateLoop()
    {
        if (_autoUpdater is null || !_settings.AutoUpdate) return;
        // Captures / mesures : pas de maj auto (évite de tuer le scénario de test).
        if (_capturePath is not null || _measureRateAfterInit is not null) return;
        var jitter = TimeSpan.FromMinutes(Random.Shared.Next(0, 31));
        _autoUpdateTimer = new DispatcherTimer { Interval = AutoUpdater.StartupDelay };
        _autoUpdateTimer.Tick += async (_, _) =>
        {
            _autoUpdateTimer.Interval = AutoUpdater.Interval + jitter;
            await RunAutoUpdateCycleAsync().ConfigureAwait(true);
        };
        _autoUpdateTimer.Start();
    }

    private async Task RunAutoUpdateCycleAsync()
    {
        if (_autoUpdater is null || !_settings.AutoUpdate) return;
        if (!UpdateConfig.IsConfigured(_settings)) return;
        try
        {
            var outcome = await _autoUpdater.CheckAndApplyAsync().ConfigureAwait(true);
            _lastUpdateCheckUtc = DateTime.UtcNow;
            ApplyUpdatePanel();
            _journal.Info(LogCategory.Sys, "auto-maj cycle : " + outcome);
        }
        catch (Exception ex)
        {
            _journal.Exception("auto-maj cycle", ex);
        }
    }

    private void Tick()
    {
        _runtime.Tick();
        var snap = _runtime.LastSnap;
        if (snap is null) return;
        double now = MonoClock.Now;
        var vm = _runtime.BuildViewModel(snap, now);
        MainWindowUiBinder.ApplyStatus(vm, StateText, DetailText, ScannerText, StateDot,
            StSignal, StStability, StLockCountdown, StRate, StLast, StMinMax, StMean, StSlope,
            StConfirm, StAuth, AuthIcon, StSource, StSilence, StRejects, StDevices, StTotal);
        ApplyApkVersionPanel();
        DrawGraph(snap, now);
        _tray?.Update(snap.Etat, _runtime.Controller.RealMode);
    }

    private void DrawGraph(EngineSnapshot s, double now)
    {
        string? msg = null;
        var v = _runtime.Verifier;
        if (s.Echantillons == 0)
        {
            msg = !_runtime.Demo && !v.HasKey ? "Aucune clé d'appairage - appairez le téléphone (panneau de droite)."
                : !_runtime.Demo && !_runtime.ScannerOk ? "Scanner Bluetooth en erreur : " + _runtime.ScannerMsg
                : "En attente d'annonces authentifiées du téléphone…";
        }
        GraphRenderer.Draw(GraphCanvas, new GraphData(
            now, _graphSpan, _runtime.Engine.GetSeries(now, _graphSpan + 1), _runtime.Engine.GetHistory(now, _graphSpan + 1),
            _settings, msg, AutoScale: _settings.GraphAutoScale,
            ShowRaw: GraphShowRawCheck.IsChecked == true,
            ShowOutliers: GraphShowOutliersCheck.IsChecked == true));
    }

    private void GraphAutoScale_Click(object sender, RoutedEventArgs e)
    {
        _settings.GraphAutoScale = GraphAutoScaleCheck.IsChecked == true;
        try { SettingsStore.Save(_settings); } catch { /* optionnel */ }
        if (_runtime.LastSnap is not null) DrawGraph(_runtime.LastSnap, MonoClock.Now);
    }

    private void GraphSeries_Click(object sender, RoutedEventArgs e)
    {
        if (_runtime.LastSnap is not null) DrawGraph(_runtime.LastSnap, MonoClock.Now);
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
        if (_runtime.LastSnap is not null) DrawGraph(_runtime.LastSnap, MonoClock.Now);
    }

    private void GraphCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_runtime.LastSnap is not null) DrawGraph(_runtime.LastSnap, MonoClock.Now);
    }

    private void SpanButton_Click(object sender, RoutedEventArgs e)
    {
        _graphSpan = _graphSpan switch { 30 => 60, 60 => 120, _ => 30 };
        SpanButton.Content = $"Fenêtre : {_graphSpan:0} s";
        if (_runtime.LastSnap is not null) DrawGraph(_runtime.LastSnap, MonoClock.Now);
    }

    private void AppendLog(string line)
    {
        _journalUi.Append(line);
        RefreshLogView(scrollToEnd: JournalAutoscrollCheck.IsChecked == true);
    }

    private void RefreshLogView(bool scrollToEnd)
    {
        LogText.Text = _journalUi.BuildDisplayText();
        if (scrollToEnd)
            LogScroll.ScrollToEnd();
    }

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
        if (e.Mode == PowerModes.Resume)
            _runtime.NotifyPowerResume();
    }

    private void RealModeToggle_Click(object sender, RoutedEventArgs e)
    {
        if (RealModeToggle.IsChecked == true)
        {
            if (!TryEnableRealMode(fromTray: false))
            {
                RealModeToggle.IsChecked = false;
                return;
            }
        }
        else
        {
            SetRealModePersisted(false);
            _journal.Info(LogCategory.Ui, "interrupteur mode : réel → simulation (persisté)");
        }
        ApplyRealModeUi();
    }

    private bool TryEnableRealMode(bool fromTray)
    {
        if (_runtime.Demo)
        {
            MessageBox.Show(this, "Le mode réel est interdit avec le signal de démonstration.", "ProximitePC",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        if (!_runtime.Verifier.HasKey)
        {
            MessageBox.Show(this, "Appairez d'abord le téléphone : sans clé, aucun signal authentifié n'est possible.",
                "ProximitePC", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        SetRealModePersisted(true);
        _journal.Info(LogCategory.Ui, fromTray
            ? "menu tray : simulation → réel (persisté)"
            : "interrupteur mode : simulation → réel (persisté)");
        return true;
    }

    private void SetRealModePersisted(bool real)
    {
        _settings.ModeReel = real;
        _runtime.Settings = _settings;
        try { SettingsStore.Save(_settings); } catch { /* optionnel */ }
        if (_runtime.Demo)
            return;
        _runtime.Controller.SetRealMode(real);
    }

    private void ApplyRealModeUi()
    {
        bool real = _runtime.Controller.RealMode;
        RealModeToggle.IsChecked = real;
        RealModeToggle.Content = "Mode réel (verrouille le PC)";
        SimulationBadge.Visibility = real ? Visibility.Collapsed : Visibility.Visible;
        _tray?.Update(_runtime.LastSnap?.Etat, real);
    }

    private void DemoCheck_Click(object sender, RoutedEventArgs e) => SetDemo(DemoCheck.IsChecked == true);

    private void SetDemo(bool on)
    {
        bool wasReal = _runtime.Controller.RealMode;
        _runtime.SetDemo(on);
        if (on && wasReal) ApplyRealModeUi();
        else if (!on) ApplyRealModeUi();
        RealModeToggle.IsEnabled = !on;
    }

    private void ApplyThresholds_Click(object sender, RoutedEventArgs e)
    {
        var form = MainWindowUiBinder.ReadThresholdForm(
            TbEntree, TbSortie, TbLoin, TbConfirmLoin, TbConfirmTend, TbFenetre, TbPerdu, TbPente);
        var err = SettingsUiService.TryParseThresholds(form, _settings, out var parsed);
        if (err is not null)
        {
            ShowThresholdMsg(err);
            return;
        }
        SetSettings(parsed, "seuils appliqués");
        ShowThresholdMsg(null);
    }

    private void ResetThresholds_Click(object sender, RoutedEventArgs e)
    {
        SetSettings(SettingsUiService.CreateDefaultPreservingMeta(_settings), "seuils remis par défaut");
        ShowThresholdMsg(null);
    }

    private void SetSettings(ProximitySettings s, string logText)
    {
        var old = _settings;
        _settings = s;
        _runtime.Settings = s;
        _runtime.ApplySettings(s);
        MainWindowUiBinder.ApplyThresholdForm(SettingsUiService.Format(s),
            TbEntree, TbSortie, TbLoin, TbConfirmLoin, TbConfirmTend, TbFenetre, TbPerdu, TbPente);
        try { SettingsStore.Save(s); }
        catch (Exception ex) { _journal.Exception("échec d'enregistrement des réglages", ex); }
        _journal.Info(LogCategory.Ui, SettingsUiService.SettingsChangeLog(logText, old, s));
    }

    private void ShowThresholdMsg(string? msg)
    {
        ThresholdMsg.Text = msg ?? "";
        ThresholdMsg.Visibility = msg is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Calibrate_Click(object sender, RoutedEventArgs e)
    {
        if (_runtime.Demo)
        {
            MessageBox.Show(this, "Désactivez le signal de démonstration : le calibrage exige le vrai signal du téléphone.",
                "Calibrage", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!_runtime.Verifier.HasKey)
        {
            MessageBox.Show(this, "Appairez d'abord le téléphone : le calibrage utilise uniquement le signal authentifié.",
                "Calibrage", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _runtime.SuspendController(true);
        var feed = new SampleFeed();
        _calFeed = feed;
        _journal.Info(LogCategory.Ui, "assistant de calibrage ouvert (actions suspendues)");
        var win = new CalibrationWindow(_settings.Clone(), feed,
            msg => _journal.Info(LogCategory.Ui, msg)) { Owner = this };
        bool? ok = win.ShowDialog();
        _calFeed = null;
        _runtime.SuspendController(false);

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

    private void RefreshKeyStatus()
    {
        KeyStatus.Text = _runtime.Verifier.HasKey
            ? "Clé d'appairage : présente (chiffrée DPAPI)"
            : "Clé d'appairage : ABSENTE - appairez le téléphone";
        KeyStatus.Foreground = _runtime.Verifier.HasKey ? UiBrushes.Green : UiBrushes.Amber;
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
        _runtime.Verifier = _verifier;
        _runtime.ResetEngineAfterKeyChange();
        if (_settings.ModeReel && !_runtime.Demo)
            _runtime.Controller.SetRealMode(true);
        ApplyRealModeUi();
        RefreshKeyStatus();
        string keyId = Convert.ToHexString(PxkVerifier.ComputeKeyId(key)).ToLowerInvariant();
        _journal.Info(LogCategory.Ui, $"nouvelle clé d'appairage générée et enregistrée (DPAPI) ; clé présente keyId={keyId} ; QR affiché");

        var win = new PairingWindow(key, () => _runtime.IsAuthenticatedWithin(8)) { Owner = this };
        win.ShowDialog();
        Array.Clear(key);
        _journal.Info(LogCategory.Ui, "fenêtre d'appairage fermée (QR masqué) ; clé présente");
    }

    private void ApplyUpdatePanel() =>
        MainWindowUiBinder.ApplyUpdatePanel(
            UpdateUiService.BuildPanel(_settings, _lastUpdateCheckUtc, _autoUpdater?.PendingReadyVersion),
            UpdateButton, VersionText);

    private void ApplyApkVersionPanel()
    {
        var view = ApkVersionStatus.Decide(new ApkVersionInputs(
            _runtime.ApkVersions.Kind,
            _runtime.ApkVersions.VersionCode,
            _latestApkCode,
            _latestApkName,
            _latestApkVerified));
        ApkVersionText.Text = view.Ligne;
        ApkVersionDot.Fill = view.Tone switch
        {
            ApkStatusTone.Vert => UiBrushes.Green,
            ApkStatusTone.Orange => UiBrushes.Amber,
            _ => UiBrushes.Gray,
        };
        ApkVersionCheckButton.Content = (!_latestApkVerified || view.Decision == ApkUpdateDecision.ADeterminer)
            ? "Vérifier"
            : "Vérifier maintenant";
        ApkVersionPhoneAgeText.Text = FormatApkPhoneAge(_runtime.ApkVersions.LastPhoneVersionUtc);
    }

    private static string FormatApkPhoneAge(DateTimeOffset? lastUtc)
    {
        if (lastUtc is null)
            return "dernière version lue sur le téléphone : aucune réponse de scan lue depuis le démarrage — le téléphone doit être sous APK 1.6.1";
        var ageSec = Math.Max(0, (int)(DateTimeOffset.UtcNow - lastUtc.Value).TotalSeconds);
        return $"dernière version lue sur le téléphone : il y a {ageSec} s";
    }

    private async void ApkVersionCheck_Click(object sender, RoutedEventArgs e) =>
        await RefreshApkLatestAsync().ConfigureAwait(true);

    private async Task RefreshApkLatestAsync()
    {
        if (_apkCheckInFlight) return;
        _apkCheckInFlight = true;
        try
        {
            // Toujours rafraîchir l'âge scan response téléphone (indépendant du réseau).
            ApkVersionPhoneAgeText.Text = FormatApkPhoneAge(_runtime.ApkVersions.LastPhoneVersionUtc);

            if (!UpdateConfig.IsConfigured(_settings))
            {
                _latestApkVerified = false;
                _latestApkCode = null;
                _latestApkName = null;
                ApplyApkVersionPanel();
                return;
            }
            var info = await ApkLatestChecker.FetchAsync(_settings).ConfigureAwait(true);
            _latestApkCode = info.VersionCode;
            _latestApkName = info.VersionName;
            _latestApkVerified = true;
            _journal.Info(LogCategory.Sys,
                $"APK dernière disponible : {info.VersionName} ({info.VersionCode})");
        }
        catch (Exception ex)
        {
            _latestApkVerified = false;
            _journal.Info(LogCategory.Sys, "APK version.json inaccessible : " + ex.Message);
        }
        finally
        {
            _apkCheckInFlight = false;
            ApplyApkVersionPanel();
        }
    }

    private void AutoUpdate_Click(object sender, RoutedEventArgs e)
    {
        _settings.AutoUpdate = AutoUpdateCheck.IsChecked == true;
        try { SettingsStore.Save(_settings); } catch { /* optionnel */ }
        _autoUpdater?.UpdateSettings(_settings);
        ApplyUpdatePanel();
        _journal.Info(LogCategory.Ui, "auto-maj : " + (_settings.AutoUpdate ? "on" : "off"));
        if (_settings.AutoUpdate && _autoUpdateTimer is null)
            ScheduleAutoUpdateLoop();
        if (!_settings.AutoUpdate && _autoUpdateTimer is not null)
        {
            _autoUpdateTimer.Stop();
            _autoUpdateTimer = null;
        }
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
        ApplyUpdatePanel();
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
            if (_settings.AutoUpdate && _autoUpdater is not null)
            {
                if (!string.IsNullOrWhiteSpace(_autoUpdater.PendingReadyVersion))
                {
                    var conf = MessageBox.Show(this,
                        $"Mise à jour {_autoUpdater.PendingReadyVersion} prête. Redémarrer maintenant pour l'installer ?",
                        "Mises à jour", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
                    if (conf == MessageBoxResult.Yes)
                        _autoUpdater.ApplyPendingIfAny();
                    return;
                }

                var outcome = await _autoUpdater.CheckAndApplyAsync();
                _lastUpdateCheckUtc = DateTime.UtcNow;
                ApplyUpdatePanel();
                if (outcome is AutoUpdateOutcome.UpToDate or AutoUpdateOutcome.AlreadyAttempted)
                {
                    MessageBox.Show(this, $"Vous avez la dernière version ({UpdateChecker.CurrentVersion}).",
                        "Mises à jour", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else if (outcome == AutoUpdateOutcome.DownloadedReady)
                {
                    var conf = MessageBox.Show(this,
                        $"Mise à jour prête (mode réel). Redémarrer pour installer ?",
                        "Mises à jour", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
                    if (conf == MessageBoxResult.Yes)
                        _autoUpdater.ApplyPendingIfAny();
                }
                // Applied / Failed / RolledBack : notification déjà émise par AutoUpdater
                return;
            }

            var info = await UpdateChecker.CheckAsync(_settings);
            _lastUpdateCheckUtc = DateTime.UtcNow;
            ApplyUpdatePanel();
            if (!info.Available)
            {
                MessageBox.Show(this, $"Vous avez la dernière version ({info.CurrentVersion}).", "Mises à jour",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                var r = MessageBox.Show(this,
                    $"Version {info.LatestVersion} disponible (actuelle : {info.CurrentVersion}).\n\nOuvrir la page de téléchargement ?",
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
            UpdateButton.IsEnabled = true;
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
            var raw = _runtime.Engine.GetSeries(now, _graphSpan + 1);
            var hist = _runtime.Engine.GetHistory(now, _graphSpan + 1);
            var decision = _runtime.LastSnap?.Decision ?? _runtime.Engine.CurrentDecision;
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
        _journal.Info(LogCategory.Ui, $"niveau de journal : {SettingsUiService.LevelLabel(old)} → {SettingsUiService.LevelLabel(level)}");
    }

    private void JournalCategory_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (JournalCategoryCombo.SelectedItem is ComboBoxItem item)
            _journalUi.CategoryFilter = item.Tag as string ?? "";
        else
            _journalUi.CategoryFilter = "";
        RefreshLogView(scrollToEnd: JournalAutoscrollCheck.IsChecked == true);
        _journal.Info(LogCategory.Ui, "filtre catégorie journal : " +
            (string.IsNullOrEmpty(_journalUi.CategoryFilter) ? "toutes" : _journalUi.CategoryFilter));
    }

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

    private void Deverrouillage_Click(object sender, RoutedEventArgs e)
    {
        var snap = _deverrouillageStatus.Evaluate(
            _settings, "—", null, _deverrouillage.HasRecentProcheAuth(DeverrouillageStatusService.ProcheAuthMaxAge));
        if (DeverrouillageCheck.IsChecked == true && !snap.CanEnableOption)
        {
            DeverrouillageCheck.IsChecked = false;
            DeverrouillageActionMessage.Text =
                "Impossible d'activer : installez le module et enregistrez votre mot de passe.";
            return;
        }

        _settings.DeverrouillageAutomatiqueExperimental = DeverrouillageCheck.IsChecked == true;
        try { SettingsStore.Save(_settings); } catch { /* optionnel */ }
        _deverrouillage.ApplySettings(_settings);
        DeverrouillageStatusText.Text = _deverrouillage.Status;
        _journal.Info(LogCategory.Ui, "déverrouillage automatique : " +
            (_settings.DeverrouillageAutomatiqueExperimental ? "on" : "off") + " — " + _deverrouillage.Status);
        RefreshDeverrouillageUi();
    }

    private void RefreshDeverrouillageUi()
    {
        var snapRuntime = _runtime.LastSnap;
        string proxLabel = snapRuntime is null ? "—" : snapRuntime.Etat switch
        {
            ProximityState.Proche => "PROCHE",
            ProximityState.Hesitant => "HÉSITANT",
            ProximityState.Loin => "LOIN",
            ProximityState.Perdu => "PERDU",
            _ => "RECHERCHE",
        };
        double? rssi = snapRuntime?.Haut ?? snapRuntime?.Dernier;
        var ui = _deverrouillageStatus.Evaluate(
            _settings, proxLabel, rssi,
            _deverrouillage.HasRecentProcheAuth(DeverrouillageStatusService.ProcheAuthMaxAge));

        DeverrouillageResumeText.Text = ui.ResumeText;
        DeverrouillageStatusDot.Fill = ui.StatusKind switch
        {
            DeverrouillageStatusKind.ActifEtPret => UiBrushes.Green,
            DeverrouillageStatusKind.MotDePasseAEnregistrer => UiBrushes.Amber,
            DeverrouillageStatusKind.ModuleNonInstalle => UiBrushes.Gray,
            _ => UiBrushes.Gray,
        };
        DeverrouillageDetailText.Text =
            $"Module : {(ui.ModuleInstalled ? "oui" : "non")}" +
            $" · Mot de passe : {(ui.SealedPasswordPresent ? "oui" : "non")}" +
            $" · Clés : {(ui.PipeKeyPresent && ui.PublicKeyPresent ? "oui" : "non")}";
        DeverrouillageProximiteText.Text = ui.RssiText is null
            ? $"Proximité : {ui.ProximityLabel}"
            : $"Proximité : {ui.ProximityLabel} ({ui.RssiText})";
        DeverrouillageStatusText.Text = _deverrouillage.Status;

        bool showInstall = ui.StatusKind == DeverrouillageStatusKind.ModuleNonInstalle;
        bool showSeal = ui.StatusKind == DeverrouillageStatusKind.MotDePasseAEnregistrer;
        bool showAdvanced = ui.ConfiguredReady;
        DeverrouillageInstallPanel.Visibility = showInstall ? Visibility.Visible : Visibility.Collapsed;
        DeverrouillageSealPanel.Visibility = showSeal ? Visibility.Visible : Visibility.Collapsed;
        DeverrouillageAdvancedExpander.Visibility = showAdvanced ? Visibility.Visible : Visibility.Collapsed;

        DeverrouillageSealButton.IsEnabled = ui.CanSealPassword;
        DeverrouillageSealButtonAdvanced.IsEnabled = ui.CanSealPassword;
        DeverrouillageTestSealButton.IsEnabled = ui.CanTestSeal;
        DeverrouillageRevokeButton.IsEnabled = ui.CanRevoke;
        DeverrouillageUninstallButton.IsEnabled = ui.CanUninstall;
        DeverrouillageInstallButton.IsEnabled = ui.CanInstall;
        DeverrouillageCheck.IsEnabled = ui.CanEnableOption || ui.OptionEnabled;

        SyncSettingsPanelForAction(ui.StatusKind);
    }

    private void SyncSettingsPanelForAction(DeverrouillageStatusKind statusKind)
    {
        bool action = SettingsPanelDecision.IsActionRequise(statusKind, DeverrouillageActionMessage.Text);
        if (SettingsPanelDecision.ActionAppeared(_settingsPanelActionWasRequise, action))
            _settingsPanelAutoExpandSuppressed = false;
        if (!action)
            _settingsPanelAutoExpandSuppressed = false;
        _settingsPanelActionWasRequise = action;
        ApplySettingsPanelLayout();
    }

    private void ApplySettingsPanelLayout()
    {
        bool show = SettingsPanelDecision.ShouldShowPanel(
            _settings.PanneauReglagesReplie,
            _settingsPanelActionWasRequise,
            _settingsPanelAutoExpandSuppressed);
        var chrome = SettingsPanelDecision.BuildChrome(show);
        SettingsGapColumn.Width = new GridLength(chrome.GapColumnWidth);
        SettingsPanelColumn.MinWidth = chrome.PanelColumnMinWidth;
        SettingsPanelColumn.Width = chrome.PanelColumnStar
            ? new GridLength(1, GridUnitType.Star)
            : new GridLength(0);
        SettingsPanelBorder.Visibility = chrome.PanelVisible ? Visibility.Visible : Visibility.Collapsed;
        MinWidth = chrome.WindowMinWidth;
        SettingsToggleButton.Content = chrome.ToggleContent;
        SettingsToggleButton.ToolTip = chrome.ToggleToolTip;
        System.Windows.Automation.AutomationProperties.SetName(SettingsToggleButton, chrome.ToggleAutomationName);
    }

    private void SettingsToggle_Click(object sender, RoutedEventArgs e)
    {
        bool currentlyShown = SettingsPanelDecision.ShouldShowPanel(
            _settings.PanneauReglagesReplie,
            _settingsPanelActionWasRequise,
            _settingsPanelAutoExpandSuppressed);
        if (currentlyShown)
        {
            _settings.PanneauReglagesReplie = true;
            if (_settingsPanelActionWasRequise)
                _settingsPanelAutoExpandSuppressed = true;
        }
        else
        {
            _settings.PanneauReglagesReplie = false;
            _settingsPanelAutoExpandSuppressed = false;
        }

        try { SettingsStore.Save(_settings); } catch { /* optionnel */ }
        ApplySettingsPanelLayout();
        _journal.Info(LogCategory.Ui, "panneau réglages : " +
            (_settings.PanneauReglagesReplie ? "préférence replié" : "préférence déplié"));
    }

    private async void DeverrouillageInstall_Click(object sender, RoutedEventArgs e)
    {
        DeverrouillageInstallButton.IsEnabled = false;
        DeverrouillageActionMessage.Text = "Préparation du paquet…";
        try
        {
            string packageDir;
            var localCandidates = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ProximitePC", "deverrouillage-paquet", DeverrouillagePaths.PackageVersion),
                @"C:\Users\e.koenig\Desktop\Outils\proximite-pc-deverrouillage\paquet",
            };
            string? usedLocal = null;
            foreach (var c in localCandidates)
            {
                if (Directory.Exists(c) && DeverrouillagePackageService.TryUseLocalPackageDir(c, out _))
                {
                    usedLocal = c;
                    break;
                }
            }

            if (usedLocal is not null)
            {
                packageDir = usedLocal;
                DeverrouillageActionMessage.Text = "Paquet local vérifié (SHA-256). Demande UAC…";
            }
            else
            {
                DeverrouillageActionMessage.Text = "Téléchargement + vérification minisign…";
                await DeverrouillagePackageService.DownloadVerifyAndExtractAsync(
                    _settings, DeverrouillagePaths.PackageVersion).ConfigureAwait(true);
                packageDir = DeverrouillagePackageService.ExtractDir;
                DeverrouillageActionMessage.Text = "Paquet téléchargé et vérifié. Demande UAC…";
            }

            if (!_deverrouillagePackage.TryLaunchInstall(packageDir, out var err))
            {
                DeverrouillageActionMessage.Text = err ?? "Échec du lancement installateur.";
                return;
            }
            DeverrouillageActionMessage.Text =
                "UAC ouverte : validez avec un compte administrateur, puis autorisez le mot de passe ici.";
            _journal.Info(LogCategory.Ui, "déverrouillage : installateur lancé (runas)");
        }
        catch (Exception ex)
        {
            DeverrouillageActionMessage.Text = "Installation : " + ex.GetType().Name + " — " + ex.Message;
            _journal.Info(LogCategory.Ui, "déverrouillage install échoué : " + ex.GetType().Name);
        }
        finally
        {
            DeverrouillageInstallButton.IsEnabled = true;
            RefreshDeverrouillageUi();
        }
    }

    private void DeverrouillageUninstall_Click(object sender, RoutedEventArgs e)
    {
        var candidates = new[]
        {
            DeverrouillagePackageService.ExtractDir,
            @"C:\Users\e.koenig\Desktop\Outils\proximite-pc-deverrouillage\paquet",
        };
        string? dir = candidates.FirstOrDefault(Directory.Exists);
        if (dir is null)
        {
            DeverrouillageActionMessage.Text =
                "Paquet introuvable pour désinstaller. Réinstallez d'abord (téléchargement) ou lancez le script du dépôt module.";
            return;
        }
        if (!_deverrouillagePackage.TryLaunchUninstall(dir, out var err))
        {
            DeverrouillageActionMessage.Text = err ?? "Échec désinstallation.";
            return;
        }
        DeverrouillageActionMessage.Text = "UAC ouverte pour désinstaller le module.";
        _journal.Info(LogCategory.Ui, "déverrouillage : désinstallateur lancé (runas)");
    }

    private void DeverrouillageSeal_Click(object sender, RoutedEventArgs e) =>
        SealPasswordFromUi(DeverrouillagePasswordBox, DeverrouillageConsentCheck.IsChecked == true);

    private void DeverrouillageSealAdvanced_Click(object sender, RoutedEventArgs e) =>
        SealPasswordFromUi(DeverrouillagePasswordBoxAdvanced, DeverrouillageConsentCheckAdvanced.IsChecked == true);

    private void SealPasswordFromUi(System.Windows.Controls.PasswordBox box, bool consent)
    {
        var pwd = box.SecurePassword;
        try
        {
            var result = _passwordSealer.SealWithConsent(pwd, consent);
            DeverrouillageActionMessage.Text = result.Message;
            if (result.Ok)
                _journal.Info(LogCategory.Ui, "déverrouillage : mot de passe scellé (OK, aucun secret journalisé)");
            else if (!string.IsNullOrEmpty(result.Message))
                _journal.Info(LogCategory.Ui, "déverrouillage : enregistrement — " + result.Message);
        }
        finally
        {
            box.Clear();
            pwd.Dispose();
            RefreshDeverrouillageUi();
        }
    }

    private void DeverrouillageTestSeal_Click(object sender, RoutedEventArgs e)
    {
        var r = _passwordSealer.TestSealedArtifacts();
        DeverrouillageActionMessage.Text = r.Message;
    }

    private void DeverrouillageRevoke_Click(object sender, RoutedEventArgs e)
    {
        var r = _passwordSealer.RevokeUserArtifacts();
        DeverrouillageActionMessage.Text = r.Message;
        if (r.NeedsAdminForRemainder)
            DeverrouillageActionMessage.Text += " Utilisez « Désinstaller » si besoin.";
        if (_settings.DeverrouillageAutomatiqueExperimental)
        {
            _settings.DeverrouillageAutomatiqueExperimental = false;
            DeverrouillageCheck.IsChecked = false;
            try { SettingsStore.Save(_settings); } catch { /* optionnel */ }
            _deverrouillage.ApplySettings(_settings);
        }
        _journal.Info(LogCategory.Ui, "déverrouillage : révocation utilisateur");
        RefreshDeverrouillageUi();
    }

    private void InitTray()
    {
        try
        {
            _tray = new TrayIconService();
            _tray.OpenRequested += () => Dispatcher.BeginInvoke(ShowFromTray);
            _tray.QuitRequested += () => Dispatcher.BeginInvoke(RequestExit);
            _tray.RealModeToggleRequested += want => Dispatcher.BeginInvoke(() =>
            {
                if (want)
                {
                    if (!TryEnableRealMode(fromTray: true))
                        ApplyRealModeUi();
                    else
                        ApplyRealModeUi();
                }
                else
                {
                    SetRealModePersisted(false);
                    _journal.Info(LogCategory.Ui, "menu tray : réel → simulation (persisté)");
                    ApplyRealModeUi();
                }
            });
            _tray.Update(_runtime.LastSnap?.Etat, _runtime.Controller.RealMode);
        }
        catch (Exception ex)
        {
            _journal.Info(LogCategory.Sys, "icône tray indisponible : " + ex.Message);
            _tray = null;
        }
    }

    private void StartShowSignalWatch()
    {
        if (Application.Current is not App app || app.ShowSignal is null) return;
        var signal = app.ShowSignal;
        _showSignalCts = new CancellationTokenSource();
        var token = _showSignalCts.Token;
        _ = Task.Run(() =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    if (signal.WaitForShowRequest(TimeSpan.FromMilliseconds(500)))
                        Dispatcher.BeginInvoke(ShowFromTray);
                }
                catch (ObjectDisposedException) { break; }
                catch (OperationCanceledException) { break; }
            }
        }, token);
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (_exitGate.IsExiting || _sessionEnding) return;
        if (WindowState == WindowState.Minimized)
            HideToTray(showBalloon: true);
    }

    private void OnApplicationSessionEnding(object sender, SessionEndingCancelEventArgs e)
    {
        // Ne jamais bloquer l'arrêt de Windows.
        _sessionEnding = true;
        e.Cancel = false;
        _exitGate.TryArm();
    }

    private void HideToTray(bool showBalloon)
    {
        if (_exitGate.IsExiting || _sessionEnding) return;
        ShowInTaskbar = false;
        Hide();
        if (showBalloon)
            _tray?.ShowFirstHideBalloonOnce();
        _tray?.Update(_runtime.LastSnap?.Etat, _runtime.Controller.RealMode);
    }

    private void ShowFromTray()
    {
        if (_exitGate.IsExiting) return;
        ShowInTaskbar = true;
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
    }

    /// <summary>Sortie réelle : Quitter / auto-maj / SessionEnding / Shutdown interne.</summary>
    private void RequestExit()
    {
        _exitGate.TryArm();
        if (Dispatcher.CheckAccess())
            Close();
        else
            Dispatcher.BeginInvoke(Close);
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        var action = CloseDecision.ForClose(_exitGate.IsExiting, _sessionEnding);
        if (action == CloseAction.HideToTray)
        {
            e.Cancel = true;
            HideToTray(showBalloon: true);
            return;
        }

        // Sortie réelle — même si la fenêtre était cachée.
        e.Cancel = false;
        _showSignalCts?.Cancel();
        try { _showSignalCts?.Dispose(); } catch { /* optionnel */ }
        _showSignalCts = null;
        try { Application.Current.SessionEnding -= OnApplicationSessionEnding; } catch { /* optionnel */ }
        try { StateChanged -= OnWindowStateChanged; } catch { /* optionnel */ }

        _timer.Stop();
        _deverrouillageRefreshTimer.Stop();
        _autoUpdateTimer?.Stop();
        try { SystemEvents.PowerModeChanged -= OnPowerModeChanged; } catch { /* optionnel */ }
        try { _tray?.Dispose(); } catch { /* optionnel */ }
        _tray = null;
        _deverrouillage.DisposeAsync().AsTask().GetAwaiter().GetResult();
        _bleWatcher.Dispose();
        _runtime.ShutdownController();
        _journal.Info(LogCategory.Sys, "ProximitePC arrêté");
        _journal.Flush(TimeSpan.FromSeconds(2));
        _journal.Dispose();
    }
}