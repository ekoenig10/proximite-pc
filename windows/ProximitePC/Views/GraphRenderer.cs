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
    bool AutoScale = true);

/// <summary>Dessin du graphe RSSI : bandes, grille, seuils, points bruts, courbes filtrees.</summary>
public static class GraphRenderer
{
    public const double FixedYMax = -35;
    public const double FixedYMin = -105;

    private static readonly Brush BandProche = Frozen(Color.FromArgb(0x30, 0x2A, 0x9D, 0x8F));
    private static readonly Brush BandHesitant = Frozen(Color.FromArgb(0x28, 0xC4, 0x8B, 0x40));
    private static readonly Brush BandLoin = Frozen(Color.FromArgb(0x30, 0xC0, 0x4B, 0x4B));
    private static readonly Brush GridBrush = Frozen(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF));
    private static readonly Brush AxisText = Frozen(Color.FromRgb(0x8E, 0x98, 0xAD));
    private static readonly Brush GreenLine = Frozen(Color.FromRgb(0x2A, 0x9D, 0x8F));
    private static readonly Brush RedLine = Frozen(Color.FromRgb(0xC0, 0x4B, 0x4B));
    private static readonly Brush RawFill = Frozen(Color.FromRgb(0x6B, 0x8C, 0xAE));
    private static readonly Brush OutlierStroke = Frozen(Color.FromRgb(0xC0, 0x7A, 0x70));
    private static readonly Brush HautLine = Frozen(Color.FromRgb(0x3D, 0x7E, 0xA6));
    private static readonly Brush BasLine = Frozen(Color.FromRgb(0xC4, 0x8B, 0x40));

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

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
        vals.Add(d.Settings.EntreeProche);
        vals.Add(d.Settings.SortieProche);
        vals.Add(d.Settings.Loin);

        if (vals.Count == 0) return (FixedYMax, FixedYMin);

        double dataMax = vals.Max();
        double dataMin = vals.Min();
        double span = Math.Max(8, dataMax - dataMin);
        double margin = Math.Max(3, span * 0.15);
        double yMax = Math.Min(-30, dataMax + margin);
        double yMin = Math.Max(-110, dataMin - margin);
        if (yMax - yMin < 12) { yMax = Math.Min(-30, yMax + 4); yMin = yMax - 12; }
        return (yMax, yMin);
    }

    public static void Draw(Canvas c, GraphData d)
    {
        double w = c.ActualWidth, h = c.ActualHeight;
        c.Children.Clear();
        if (w < 80 || h < 80) return;

        var (yMax, yMin) = ComputeYRange(d);

        const double left = 50, right = 12, top = 10, bottom = 26;
        double x0 = left, x1 = w - right, y0 = top, y1 = h - bottom;
        double pw = x1 - x0, ph = y1 - y0;

        double Y(double v) => y0 + (yMax - Math.Clamp(v, yMin, yMax)) / (yMax - yMin) * ph;
        double X(double t) => x0 + (t - (d.Now - d.Span)) / d.Span * pw;

        var s = d.Settings;
        double yEntree = Y(s.EntreeProche), yLoin = Y(s.Loin), ySortie = Y(s.SortieProche);

        AddRect(c, x0, y0, pw, Math.Max(0, yEntree - y0), BandProche);
        AddRect(c, x0, yEntree, pw, Math.Max(0, yLoin - yEntree), BandHesitant);
        AddRect(c, x0, yLoin, pw, Math.Max(0, y1 - yLoin), BandLoin);
        AddText(c, "PROCHE", x1 - 4, y0 + 2, GreenLine, 11, 80, TextAlignment.Right, bold: true, opacity: 0.8);
        AddText(c, "HÉSITANT", x1 - 4, Math.Min(yEntree, y1 - 16) + 2, BasLine, 11, 80, TextAlignment.Right, bold: true, opacity: 0.8);
        AddText(c, "LOIN", x1 - 4, Math.Max(yLoin, y0) + 2, RedLine, 11, 80, TextAlignment.Right, bold: true, opacity: 0.8);

        double stepDb = (yMax - yMin) <= 20 ? 2 : (yMax - yMin) <= 40 ? 5 : 10;
        double first = Math.Floor(yMax / stepDb) * stepDb;
        for (double v = first; v >= yMin - 0.01; v -= stepDb)
        {
            double y = Y(v);
            if (y < y0 - 1 || y > y1 + 1) continue;
            AddLine(c, x0, y, x1, y, GridBrush, 1, null);
            AddText(c, v.ToString("0"), x0 - 6, y - 8, AxisText, 11, 38, TextAlignment.Right);
        }

        double step = d.Span <= 30 ? 5 : d.Span <= 60 ? 10 : 20;
        for (double age = 0; age <= d.Span + 0.001; age += step)
        {
            double x = X(d.Now - age);
            AddLine(c, x, y0, x, y1, GridBrush, 1, null);
            AddText(c, age == 0 ? "0" : "-" + age.ToString("0") + " s", x - 20, y1 + 4, AxisText, 11, 40, TextAlignment.Center);
        }

        var frame = new Rectangle { Width = pw, Height = ph, Stroke = GridBrush, StrokeThickness = 1 };
        Canvas.SetLeft(frame, x0);
        Canvas.SetTop(frame, y0);
        c.Children.Add(frame);

        AddLine(c, x0, yEntree, x1, yEntree, GreenLine, 1.5, null);
        AddLine(c, x0, ySortie, x1, ySortie, GreenLine, 1.2, new DoubleCollection { 4, 3 });
        AddLine(c, x0, yLoin, x1, yLoin, RedLine, 1.5, null);
        AddText(c, $"entrée {s.EntreeProche:0}", x0 + 4, yEntree - 15, GreenLine, 10.5, 90, TextAlignment.Left);
        AddText(c, $"sortie {s.SortieProche:0}", x0 + 4, ySortie + 1, GreenLine, 10.5, 90, TextAlignment.Left, opacity: 0.8);
        AddText(c, $"loin {s.Loin:0}", x0 + 4, yLoin + 1, RedLine, 10.5, 90, TextAlignment.Left);

        DrawCurve(c, d.History, p => p.Bas, X, Y, BasLine, 1.6, d, new DoubleCollection { 5, 3 });
        DrawCurve(c, d.History, p => p.Haut, X, Y, HautLine, 2.6, d, null);

        foreach (var p in d.Raw)
        {
            if (p.T < d.Now - d.Span - 0.5) continue;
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

        if (!string.IsNullOrEmpty(d.Message))
        {
            var t = new TextBlock
            {
                Text = d.Message,
                Foreground = Brushes.White,
                FontSize = 15,
                Opacity = 0.85,
                TextAlignment = TextAlignment.Center,
                Width = Math.Min(pw - 40, 520),
                TextWrapping = TextWrapping.Wrap,
            };
            Canvas.SetLeft(t, x0 + (pw - t.Width) / 2);
            Canvas.SetTop(t, y0 + ph * 0.38);
            c.Children.Add(t);
        }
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
        double left = align == TextAlignment.Right && width > 0 ? x - width : x;
        Canvas.SetLeft(t, left);
        Canvas.SetTop(t, y);
        c.Children.Add(t);
    }
}
