using ProximitePC.Engine;
using ProximitePC.Views;
using Xunit;

namespace ProximitePC.Tests;

public class GraphRangeTests
{
    private static GraphData Data(double[] rssi, bool auto, ProximitySettings? s = null)
    {
        s ??= new ProximitySettings(); // seuils -72/-78/-88
        var now = 60.0;
        var raw = rssi.Select((v, i) => new RssiPoint(now - (rssi.Length - 1 - i) * 0.5, v, false)).ToArray();
        var hist = rssi.Select((v, i) => new EstimatePoint(now - (rssi.Length - 1 - i) * 0.5, v + 0.5, v - 0.5)).ToArray();
        return new GraphData(now, 30, raw, hist, s, null, AutoScale: auto);
    }

    [Fact]
    public void Auto_garde_les_trois_seuils_visibles()
    {
        // Données -64…-70 ; les seuils (loin -88) doivent élargir l'axe (min ≤ loin − 5).
        var s = new ProximitySettings();
        var d = Data(new[] { -64.0, -66, -68, -70, -65, -67 }, auto: true, s);
        var (yMax, yMin) = GraphRenderer.ComputeYRange(d);
        Assert.True(yMax >= s.EntreeProche, $"yMax={yMax} doit couvrir entrée {s.EntreeProche}");
        Assert.True(yMin <= s.Loin - 5, $"yMin={yMin} doit être ≤ loin−5 ({s.Loin - 5})");
        Assert.True(yMax - yMin >= GraphRenderer.MinAutoSpanDb);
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
    public void Sans_series_mais_avec_seuils_elargit()
    {
        var s = new ProximitySettings();
        var d = new GraphData(10, 60, Array.Empty<RssiPoint>(), Array.Empty<EstimatePoint>(),
            s, null, AutoScale: true);
        var (yMax, yMin) = GraphRenderer.ComputeYRange(d);
        Assert.True(yMax >= s.EntreeProche);
        Assert.True(yMin <= s.Loin - 5);
    }
}
