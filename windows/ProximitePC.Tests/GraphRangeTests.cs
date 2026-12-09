using ProximitePC.Engine;
using ProximitePC.Views;
using Xunit;

namespace ProximitePC.Tests;

public class GraphRangeTests
{
    private static GraphData Data(double[] rssi, bool auto, ProximitySettings? s = null)
    {
        s ??= new ProximitySettings(); // seuils -72/-78/-88 hors d'une fenêtre -64…-70
        var now = 60.0;
        var raw = rssi.Select((v, i) => new RssiPoint(now - (rssi.Length - 1 - i) * 0.5, v, false)).ToArray();
        var hist = rssi.Select((v, i) => new EstimatePoint(now - (rssi.Length - 1 - i) * 0.5, v + 0.5, v - 0.5)).ToArray();
        return new GraphData(now, 30, raw, hist, s, null, AutoScale: auto);
    }

    [Fact]
    public void Auto_zoom_sur_donnees_visibles_sans_seuils()
    {
        // Données -64…-70 ; seuils LOIN -88 ne doivent PAS élargir l'axe jusqu'à -90.
        var d = Data(new[] { -64.0, -66, -68, -70, -65, -67 }, auto: true);
        var (yMax, yMin) = GraphRenderer.ComputeYRange(d);
        Assert.True(yMax >= -64 && yMax <= -60, $"yMax={yMax}");
        Assert.True(yMin <= -70 && yMin >= -76, $"yMin={yMin}");
        Assert.True(yMax - yMin >= GraphRenderer.MinAutoSpanDb);
        Assert.True(yMin > -85, "les seuils LOIN ne doivent pas tirer l'axe");
    }

    [Fact]
    public void Echelle_fixe_ignore_les_donnees()
    {
        var d = Data(new[] { -64.0, -65 }, auto: false);
        var (yMax, yMin) = GraphRenderer.ComputeYRange(d);
        Assert.Equal(GraphRenderer.FixedYMax, yMax);
        Assert.Equal(GraphRenderer.FixedYMin, yMin);
    }

    [Fact]
    public void Sans_donnees_retourne_echelle_fixe()
    {
        var d = new GraphData(10, 60, Array.Empty<RssiPoint>(), Array.Empty<EstimatePoint>(),
            new ProximitySettings(), null, AutoScale: true);
        var (yMax, yMin) = GraphRenderer.ComputeYRange(d);
        Assert.Equal(GraphRenderer.FixedYMax, yMax);
        Assert.Equal(GraphRenderer.FixedYMin, yMin);
    }
}
