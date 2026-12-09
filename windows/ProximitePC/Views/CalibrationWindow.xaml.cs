using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using ProximitePC.Engine;

namespace ProximitePC.Views;

/// <summary>Assistant de calibrage en 4 etapes (colle, 2 m, 5 m, 10 m), 20 s chacune, puis validation par l'utilisateur.</summary>
public partial class CalibrationWindow : Window
{
    private const double PrepSec = 5;
    private const double MeasureSec = 20;

    private static readonly string[] Help =
    {
        "Posez le téléphone contre le PC (contre le boîtier ou le clavier) et ne bougez plus.",
        "Tenez-vous à environ 2 mètres du PC, téléphone sur vous (poche ou main). Tout ce qui est à 2 m ou moins restera PROCHE.",
        "Éloignez-vous à environ 5 mètres. Le verrouillage ne doit se déclencher qu'au-delà de cette distance.",
        "Éloignez-vous à environ 10 mètres (ou hors de portée claire) pour ancrer le LOIN lointain.",
    };

    private readonly ProximitySettings _current;
    private readonly SampleFeed _feed;
    private readonly Action<string>? _log;
    private readonly Dictionary<CalibrationStep, List<double>> _samples = new();
    private readonly List<double> _live = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private int _step;
    private bool _running;
    private double _phaseStart;
    private bool _measuring;

    public CalibrationResult? Result { get; private set; }

    public CalibrationWindow(ProximitySettings current, SampleFeed feed, Action<string>? log = null)
    {
        InitializeComponent();
        WindowHelper.ApplyDarkTitleBar(this);
        _current = current;
        _feed = feed;
        _log = log;
        _feed.Sample += OnSample;
        _timer.Tick += (_, _) => OnTick();
        Closed += (_, _) =>
        {
            _timer.Stop();
            _feed.Sample -= OnSample;
        };
        ShowStep();
    }

    private CalibrationStep Step => (CalibrationStep)_step;

    private void ShowStep()
    {
        StepCounter.Text = $"Étape {_step + 1} / 4";
        StepTitle.Text = Calibrator.StepTitle(Step);
        StepHelp.Text = Help[_step];
        PhaseText.Text = "Prêt. Positionnez-vous puis cliquez sur « Démarrer ».";
        Progress.Value = 0;
        SampleCount.Text = "0 mesure";
        LiveRssi.Text = "– dBm";
        StartButton.IsEnabled = true;
        _live.Clear();
        DrawLive();
        _log?.Invoke($"calibrage étape {_step + 1}/4 prête : {Calibrator.StepTitle(Step)}");
    }

    private void Start_Click(object sender, RoutedEventArgs e)
    {
        _running = true;
        _measuring = false;
        _phaseStart = MonoClock.Now;
        _samples[Step] = new List<double>();
        _live.Clear();
        StartButton.IsEnabled = false;
        _timer.Start();
        _log?.Invoke($"calibrage étape {_step + 1}/4 démarrée : {Calibrator.StepTitle(Step)}");
    }

    private void OnSample(double rssi)
    {
        if (!_running) return;
        LiveRssi.Text = $"{rssi:0} dBm";
        if (!_measuring) return;
        _samples[Step].Add(rssi);
        _live.Add(rssi);
        SampleCount.Text = $"{_samples[Step].Count} mesure(s)";
    }

    private void OnTick()
    {
        if (!_running) return;
        double elapsed = MonoClock.Now - _phaseStart;
        if (!_measuring)
        {
            double left = PrepSec - elapsed;
            if (left > 0)
            {
                PhaseText.Text = $"Placez-vous… la mesure commence dans {Math.Ceiling(left):0} s";
                Progress.Value = 0;
                return;
            }
            _measuring = true;
            _phaseStart = MonoClock.Now;
            elapsed = 0;
        }

        PhaseText.Text = $"Mesure en cours : {Math.Max(0, Math.Ceiling(MeasureSec - elapsed)):0} s restantes - ne changez pas de position";
        Progress.Value = Math.Min(1, elapsed / MeasureSec);
        DrawLive();
        if (elapsed < MeasureSec) return;

        _running = false;
        _measuring = false;
        _timer.Stop();
        var list = _samples.GetValueOrDefault(Step) ?? new List<double>();
        string med = "–", min = "–", max = "–";
        if (list.Count > 0)
        {
            var ordered = list.OrderBy(x => x).ToList();
            med = ordered[ordered.Count / 2].ToString("0.0");
            min = ordered[0].ToString("0.0");
            max = ordered[^1].ToString("0.0");
        }
        _log?.Invoke(
            $"calibrage étape {_step + 1}/4 terminée : {Calibrator.StepTitle(Step)} " +
            $"n={list.Count} median={med} min={min} max={max}");
        if (_step < 3)
        {
            _step++;
            ShowStep();
        }
        else
        {
            ShowResult();
        }
    }

    private void DrawLive()
    {
        var c = LiveCanvas;
        c.Children.Clear();
        double w = c.ActualWidth, h = c.ActualHeight;
        if (w < 20 || h < 20 || _live.Count == 0) return;
        const double lo = -105, hi = -35;
        int n = _live.Count;
        var pts = new PointCollection();
        for (int i = 0; i < n; i++)
        {
            double x = n == 1 ? w / 2 : i * (w - 8) / (n - 1) + 4;
            double y = (hi - Math.Clamp(_live[i], lo, hi)) / (hi - lo) * (h - 8) + 4;
            pts.Add(new Point(x, y));
            var e = new Ellipse { Width = 5, Height = 5, Fill = new SolidColorBrush(Color.FromRgb(0x8F, 0xB8, 0xFF)) };
            Canvas.SetLeft(e, x - 2.5);
            Canvas.SetTop(e, y - 2.5);
            c.Children.Add(e);
        }
        if (pts.Count > 1)
            c.Children.Add(new Polyline { Points = pts, Stroke = new SolidColorBrush(Color.FromRgb(0x4D, 0xD0, 0xE1)), StrokeThickness = 1.5, Opacity = 0.7 });
    }

    // ------------------------------------------------------------------ resultats

    private void ShowResult()
    {
        Result = Calibrator.Compute(_samples, _current);
        WizardPanel.Visibility = Visibility.Collapsed;
        ResultPanel.Visibility = Visibility.Visible;

        var sb = new StringBuilder();
        sb.AppendLine("étape                                 n    p10   p25   p50   p90");
        foreach (var st in Result.Steps)
        {
            string name = Calibrator.StepTitle(st.Step);
            if (name.Length > 36) name = name[..36];
            sb.AppendLine(st.N == 0
                ? $"{name,-36} {st.N,3}      -     -     -     -"
                : $"{name,-36} {st.N,3}  {st.P10,5:0}  {st.P25,5:0}  {st.P50,5:0}  {st.P90,5:0}");
        }
        TableText.Text = sb.ToString().TrimEnd();

        var p = Result.Proposed;
        ProposedText.Text = $"Seuils proposés : entrée PROCHE {p.EntreeProche:0}  ·  sortie PROCHE {p.SortieProche:0}  ·  LOIN {p.Loin:0} dBm";
        WarningText.Text = string.Join(Environment.NewLine, Result.Warnings.Select(w => "• " + w));
        WarningText.Visibility = Result.Warnings.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        ApplyButton.IsEnabled = Math.Abs(p.EntreeProche - _current.EntreeProche) > 1e-9
                                || Math.Abs(p.SortieProche - _current.SortieProche) > 1e-9
                                || Math.Abs(p.Loin - _current.Loin) > 1e-9;
        Dispatcher.BeginInvoke(DrawDistributions, DispatcherPriority.Loaded);
    }

    private void DrawDistributions()
    {
        if (Result is null) return;
        var c = DistCanvas;
        c.Children.Clear();
        double w = c.ActualWidth, h = c.ActualHeight;
        if (w < 100 || h < 100) return;

        const double xmin = -100, xmax = -35, left = 150, right = 14, top = 12, bottom = 26;
        double pw = w - left - right;
        double X(double v) => left + (Math.Clamp(v, xmin, xmax) - xmin) / (xmax - xmin) * pw;
        var grid = new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF));
        var dim = new SolidColorBrush(Color.FromRgb(0x8E, 0x98, 0xAD));

        for (int v = -100; v <= -40; v += 10)
        {
            double x = X(v);
            c.Children.Add(new Line { X1 = x, X2 = x, Y1 = top, Y2 = h - bottom, Stroke = grid, StrokeThickness = 1 });
            Label(c, v.ToString(), x - 18, h - bottom + 4, 36, dim, TextAlignment.Center);
        }

        var colors = new[] { "#3DDC84", "#4DD0E1", "#FFB020", "#FF5C5C" };
        double rowH = (h - top - bottom) / 4;
        for (int i = 0; i < Result.Steps.Count; i++)
        {
            var st = Result.Steps[i];
            double cy = top + rowH * i + rowH / 2;
            var brush = (Brush)new BrushConverter().ConvertFromString(colors[i])!;
            Label(c, Calibrator.StepTitle(st.Step).Split(',')[0], 4, cy - 9, left - 10, Brushes.White, TextAlignment.Left);
            if (st.N == 0) continue;

            var bar = new Rectangle
            {
                Width = Math.Max(2, X(st.P90) - X(st.P10)),
                Height = 12,
                RadiusX = 6,
                RadiusY = 6,
                Fill = brush,
                Opacity = 0.35,
            };
            Canvas.SetLeft(bar, X(st.P10));
            Canvas.SetTop(bar, cy - 6);
            c.Children.Add(bar);

            var box = new Rectangle { Width = Math.Max(2, X(st.P50) - X(st.P25)), Height = 12, Fill = brush, Opacity = 0.9 };
            Canvas.SetLeft(box, X(st.P25));
            Canvas.SetTop(box, cy - 6);
            c.Children.Add(box);

            c.Children.Add(new Line { X1 = X(st.P50), X2 = X(st.P50), Y1 = cy - 10, Y2 = cy + 10, Stroke = Brushes.White, StrokeThickness = 2 });
        }

        void Threshold(double v, string label, string color, bool dashed)
        {
            double x = X(v);
            var l = new Line { X1 = x, X2 = x, Y1 = top, Y2 = h - bottom, Stroke = (Brush)new BrushConverter().ConvertFromString(color)!, StrokeThickness = 1.6 };
            if (dashed) l.StrokeDashArray = new DoubleCollection { 4, 3 };
            c.Children.Add(l);
            Label(c, label, x - 30, top - 2, 60, l.Stroke, TextAlignment.Center);
        }
        var p = Result.Proposed;
        Threshold(p.EntreeProche, "entrée", "#3DDC84", false);
        Threshold(p.SortieProche, "sortie", "#3DDC84", true);
        Threshold(p.Loin, "loin", "#FF5C5C", false);
    }

    private static void Label(Canvas c, string text, double x, double y, double width, Brush brush, TextAlignment align)
    {
        var t = new TextBlock { Text = text, Foreground = brush, FontSize = 11, Width = width, TextAlignment = align, TextWrapping = TextWrapping.NoWrap };
        Canvas.SetLeft(t, x);
        Canvas.SetTop(t, y);
        c.Children.Add(t);
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void Restart_Click(object sender, RoutedEventArgs e)
    {
        _samples.Clear();
        _step = 0;
        Result = null;
        ResultPanel.Visibility = Visibility.Collapsed;
        WizardPanel.Visibility = Visibility.Visible;
        ShowStep();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Result = null;
        DialogResult = false;
        Close();
    }
}
