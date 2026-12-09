using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using ProximitePC.Engine;

namespace ProximitePC.Views;

public sealed record GraphData(
    double Now,
    double Span,
    RssiPoint[] Raw,
    EstimatePoint[] History,
    ProximitySettings Settings,
    string? Message,
    bool AutoScale = true,
    bool ShowRaw = false,
    bool ShowOutliers = false);

/// <summary>Dessin du graphe RSSI : bandes, grille, seuils, points bruts, courbes filtrees.</summary>
public static class GraphRenderer
{
    public const double FixedYMax = -35;
    public const double FixedYMin = -105;
    public const double MinAutoSpanDb = 10;
    public const double AutoMarginDb = 2;
    public const double LabelMinGapPx = 14;

    // Bandes neutres 6–8 % (vert / ambre / rouge thème — pas de teinte brune/teal)
    private static Brush BandProcheBrush() => AlphaBrush("GreenBrush", 0x14, 0x3D, 0xDC, 0x84);
    private static Brush BandHesitantBrush() => AlphaBrush("AmberBrush", 0x12, 0xFF, 0xB0, 0x20);
    private static Brush BandLoinBrush() => AlphaBrush("RedBrush", 0x14, 0xFF, 0x6B, 0x6B);

    private static Brush AlphaBrush(string key, byte a, byte r, byte g, byte b)
    {
        try
        {
            if (Application.Current?.Resources[key] is SolidColorBrush br)
            {
                var c = br.Color;
                return Frozen(Color.FromArgb(a, c.R, c.G, c.B));
            }
        }
        catch { /* fallback */ }
        return Frozen(Color.FromArgb(a, r, g, b));
    }
    private static readonly Brush GreenLine = Frozen(Color.FromRgb(0x3D, 0xDC, 0x84));
    private static readonly Brush RedLine = Frozen(Color.FromRgb(0xFF, 0x6B, 0x6B));
    private static readonly Brush RawFill = Frozen(Color.FromRgb(0x6B, 0x8C, 0xAE));
    private static readonly Brush OutlierStroke = Frozen(Color.FromRgb(0xC0, 0x7A, 0x70));
    private static readonly Brush HautLine = Frozen(Color.FromRgb(0x4C, 0xC2, 0xFF));
    private static readonly Brush BasLine = Frozen(Color.FromRgb(0xFF, 0xB0, 0x20));
    private static readonly Brush AxisFallback = Frozen(Color.FromRgb(0xC2, 0xC2, 0xC2));
    private static readonly Brush GridFallback = Frozen(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Brush Res(string key, Brush fallback)
    {
        if (Application.Current?.Resources[key] is Brush b) return b;
        return fallback;
    }

    /// <summary>
    /// Plage Y auto : données + les 3 seuils visibles ; yMin ≤ seuil loin − 5.
    /// </summary>
    public static (double YMax, double YMin) ComputeYRange(GraphData d)
    {
        if (!d.AutoScale) return (FixedYMax, FixedYMin);

        var vals = new List<double>();
        foreach (var p in d.Raw)
            if (p.T >= d.Now - d.Span - 0.5) vals.Add(p.Rssi);
        foreach (var p in d.History)
            if (p.T >= d.Now - d.Span)
            {
                vals.Add(p.Haut);
                vals.Add(p.Bas);
            }

        var s = d.Settings;
        vals.Add(s.EntreeProche);
        vals.Add(s.SortieProche);
        vals.Add(s.Loin);

        if (vals.Count == 0) return (FixedYMax, FixedYMin);

        double dataMax = vals.Max();
        double dataMin = vals.Min();
        double yMin = Math.Min(dataMin, s.Loin - 5);
        double yMax = dataMax;
        double span = Math.Max(MinAutoSpanDb, yMax - yMin);
        double margin = Math.Max(AutoMarginDb, span * 0.08);
        yMax = Math.Min(-30, yMax + margin);
        yMin = Math.Max(-110, Math.Min(yMin - margin, s.Loin - 5));
        if (yMax - yMin < MinAutoSpanDb)
        {
            yMax = Math.Min(-30, yMin + MinAutoSpanDb);
            if (yMax - yMin < MinAutoSpanDb)
                yMin = yMax - MinAutoSpanDb;
        }
        return (yMax, yMin);
    }

    public static void Draw(Canvas c, GraphData d)
    {
        double w = c.ActualWidth, h = c.ActualHeight;
        c.Children.Clear();
        if (w < 80 || h < 80) return;

        var (yMax, yMin) = ComputeYRange(d);
        var axisText = Res("GraphAxisBrush", AxisFallback);
        var gridBrush = Res("GraphGridBrush", GridFallback);

        const double left = 50, right = 88, top = 10, bottom = 26;
        double x0 = left, x1 = w - right, y0 = top, y1 = h - bottom;
        double pw = x1 - x0, ph = y1 - y0;

        double Y(double v) => y0 + (yMax - Math.Clamp(v, yMin, yMax)) / (yMax - yMin) * ph;
        double X(double t) => x0 + (t - (d.Now - d.Span)) / d.Span * pw;

        var s = d.Settings;

        if (s.EntreeProche < yMax)
        {
            double yEnd = s.EntreeProche > yMin ? Y(s.EntreeProche) : y1;
            AddRect(c, x0, y0, pw, Math.Max(0, yEnd - y0), BandProcheBrush());
        }
        if (s.Loin < yMax && s.EntreeProche > yMin)
        {
            double yA = Math.Max(y0, s.EntreeProche <= yMax ? Y(s.EntreeProche) : y0);
            double yB = Math.Min(y1, s.Loin >= yMin ? Y(s.Loin) : y1);
            AddRect(c, x0, yA, pw, Math.Max(0, yB - yA), BandHesitantBrush());
        }
        if (s.Loin > yMin)
        {
            double yStart = s.Loin < yMax ? Y(s.Loin) : y0;
            AddRect(c, x0, yStart, pw, Math.Max(0, y1 - yStart), BandLoinBrush());
        }

        double stepDb = (yMax - yMin) <= 16 ? 2 : (yMax - yMin) <= 40 ? 5 : 10;
        double first = Math.Floor(yMax / stepDb) * stepDb;
        for (double v = first; v >= yMin - 0.01; v -= stepDb)
        {
            double y = Y(v);
            if (y < y0 - 1 || y > y1 + 1) continue;
            AddLine(c, x0, y, x1, y, gridBrush, 1, null);
            AddText(c, v.ToString("0"), x0 - 6, y - 8, axisText, 11, 38, TextAlignment.Right);
        }

        double step = d.Span <= 30 ? 5 : d.Span <= 60 ? 10 : 20;
        for (double age = 0; age <= d.Span + 0.001; age += step)
        {
            double x = X(d.Now - age);
            AddLine(c, x, y0, x, y1, gridBrush, 1, null);
            AddText(c, age == 0 ? "0" : "-" + age.ToString("0") + " s", x - 20, y1 + 4, axisText, 11, 40, TextAlignment.Center);
        }

        var frame = new Rectangle { Width = pw, Height = ph, Stroke = gridBrush, StrokeThickness = 1 };
        Canvas.SetLeft(frame, x0);
        Canvas.SetTop(frame, y0);
        c.Children.Add(frame);

        var labelSlots = new List<(double Y, string Text, Brush Brush)>();
        void AddThreshold(double value, string label, Brush brush, bool dashed)
        {
            if (value >= yMin && value <= yMax)
            {
                double y = Y(value);
                AddLine(c, x0, y, x1, y, brush, dashed ? 1.0 : 1.2, dashed ? new DoubleCollection { 4, 3 } : null);
                labelSlots.Add((y - (dashed ? 0 : 7), label, brush));
            }
            else if (value > yMax)
                labelSlots.Add((y0 + 2, label + " ▴", brush));
            else
                labelSlots.Add((y1 - 16, label + " ▾", brush));
        }

        AddThreshold(s.EntreeProche, $"proche {s.EntreeProche:0}", GreenLine, dashed: false);
        AddThreshold(s.SortieProche, $"sortie {s.SortieProche:0}", GreenLine, dashed: true);
        AddThreshold(s.Loin, $"loin {s.Loin:0}", RedLine, dashed: false);

        PlaceLabelsRight(c, labelSlots, x1 + 4, y0, y1);

        DrawCurve(c, d.History, p => p.Bas, X, Y, BasLine, 1.6, d, new DoubleCollection { 5, 3 });
        DrawCurve(c, d.History, p => p.Haut, X, Y, HautLine, 2.4, d, null);

        if (d.ShowRaw || d.ShowOutliers)
        {
            foreach (var p in d.Raw)
            {
                if (p.T < d.Now - d.Span - 0.5) continue;
                if (p.Outlier && !d.ShowOutliers) continue;
                if (!p.Outlier && !d.ShowRaw) continue;
                double px = X(p.T), py = Y(p.Rssi);
                var e = new Ellipse { Width = 6, Height = 6 };
                if (p.Outlier)
                {
                    e.Fill = Brushes.Transparent;
                    e.Stroke = OutlierStroke;
                    e.StrokeThickness = 1.3;
                }
                else
                {
                    e.Fill = RawFill;
                    e.Opacity = 0.9;
                }
                Canvas.SetLeft(e, px - 3);
                Canvas.SetTop(e, py - 3);
                c.Children.Add(e);
            }
        }

        if (!string.IsNullOrEmpty(d.Message))
        {
            var t = new TextBlock
            {
                Text = d.Message,
                Foreground = axisText,
                FontSize = 14,
                Opacity = 0.95,
                TextAlignment = TextAlignment.Center,
                Width = Math.Min(pw - 40, 520),
                TextWrapping = TextWrapping.Wrap,
            };
            Canvas.SetLeft(t, x0 + (pw - t.Width) / 2);
            Canvas.SetTop(t, y0 + ph * 0.38);
            c.Children.Add(t);
        }
    }

    /// <summary>Place les libellés à droite en décalant si écart &lt; 14 px.</summary>
    private static void PlaceLabelsRight(Canvas c, List<(double Y, string Text, Brush Brush)> slots,
        double x, double y0, double y1)
    {
        if (slots.Count == 0) return;
        slots.Sort((a, b) => a.Y.CompareTo(b.Y));
        var placed = new double[slots.Count];
        for (int i = 0; i < slots.Count; i++)
        {
            double y = Math.Clamp(slots[i].Y, y0, y1 - 14);
            if (i > 0 && y - placed[i - 1] < LabelMinGapPx)
                y = placed[i - 1] + LabelMinGapPx;
            if (y > y1 - 14)
            {
                // Remonter la chaîne depuis le bas
                y = y1 - 14;
                for (int j = i; j >= 0; j--)
                {
                    if (j < i && placed[j] > y - LabelMinGapPx * (i - j))
                        placed[j] = y - LabelMinGapPx * (i - j);
                    if (j == i) placed[j] = y;
                }
                for (int j = 1; j <= i; j++)
                    if (placed[j] - placed[j - 1] < LabelMinGapPx)
                        placed[j] = placed[j - 1] + LabelMinGapPx;
            }
            else placed[i] = y;
        }

        for (int i = 0; i < slots.Count; i++)
            AddText(c, slots[i].Text, x, placed[i], slots[i].Brush, 10.5, 80, TextAlignment.Left, opacity: 0.95);
    }

    private static void DrawCurve(Canvas c, EstimatePoint[] hist, Func<EstimatePoint, double> sel,
        Func<double, double> X, Func<double, double> Y, Brush brush, double thickness, GraphData d, DoubleCollection? dash)
    {
        PointCollection? pts = null;
        double lastT = double.NegativeInfinity;

        void Flush()
        {
            if (pts is { Count: >= 2 })
            {
                var pl = new Polyline
                {
                    Points = pts,
                    Stroke = brush,
                    StrokeThickness = thickness,
                    StrokeLineJoin = PenLineJoin.Round,
                };
                if (dash is not null) pl.StrokeDashArray = dash;
                c.Children.Add(pl);
            }
            pts = null;
        }

        foreach (var p in hist)
        {
            if (p.T < d.Now - d.Span) continue;
            if (p.T - lastT > 3.0) Flush();
            pts ??= new PointCollection();
            pts.Add(new Point(X(p.T), Y(sel(p))));
            lastT = p.T;
        }
        Flush();
    }

    private static void AddRect(Canvas c, double x, double y, double w, double h, Brush fill)
    {
        if (w <= 0 || h <= 0) return;
        var r = new Rectangle { Width = w, Height = h, Fill = fill };
        Canvas.SetLeft(r, x);
        Canvas.SetTop(r, y);
        c.Children.Add(r);
    }

    private static void AddLine(Canvas c, double x1, double y1, double x2, double y2, Brush stroke, double thickness, DoubleCollection? dash)
    {
        var l = new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = stroke, StrokeThickness = thickness };
        if (dash is not null) l.StrokeDashArray = dash;
        c.Children.Add(l);
    }

    private static void AddText(Canvas c, string text, double x, double y, Brush brush, double size, double width,
        TextAlignment align, bool bold = false, double opacity = 1.0)
    {
        var t = new TextBlock
        {
            Text = text,
            Foreground = brush,
            FontSize = size,
            Width = width,
            TextAlignment = align,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            Opacity = opacity,
            TextWrapping = TextWrapping.NoWrap,
        };
        double leftPos = align == TextAlignment.Right && width > 0 ? x - width : x;
        Canvas.SetLeft(t, leftPos);
        Canvas.SetTop(t, y);
        c.Children.Add(t);
    }
}
