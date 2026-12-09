using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

public class HampelTests
{
    [Fact]
    public void Un_creux_isole_est_rejete()
    {
        double[] x = { -62, -63, -61, -62, -85, -63, -62, -61, -62, -63 };
        var flags = HampelFilter.Outliers(x);
        Assert.True(flags[4]);
        Assert.Equal(1, flags.Count(f => f));
        var filtre = HampelFilter.Filter(x);
        Assert.Equal(9, filtre.Length);
        Assert.DoesNotContain(-85.0, filtre);
    }

    [Fact]
    public void Un_pic_isole_est_rejete()
    {
        double[] x = { -70, -71, -69, -70, -45, -70, -71, -69, -70 };
        Assert.True(HampelFilter.Outliers(x)[4]);
    }

    [Fact]
    public void Signal_stable_sans_rejet_meme_si_mad_nul()
    {
        var x = Enumerable.Repeat(-65.0, 12).ToArray();
        Assert.All(HampelFilter.Outliers(x), f => Assert.False(f));
        // petites variations (plancher de sigma = 1 dB => seuil 3 dB)
        double[] y = { -65, -66, -65, -64, -65, -66, -65, -64, -65 };
        Assert.All(HampelFilter.Outliers(y), f => Assert.False(f));
    }

    [Fact]
    public void Trop_peu_de_points_aucun_rejet()
    {
        double[] x = { -60, -90, -60 };
        Assert.All(HampelFilter.Outliers(x), f => Assert.False(f));
    }

    [Fact]
    public void Un_vrai_changement_de_niveau_est_conserve()
    {
        // depart : le signal passe de -62 a -88 de facon durable, ce n'est pas du bruit
        double[] x = { -62, -63, -62, -61, -88, -89, -88, -90, -89, -88 };
        var kept = HampelFilter.Filter(x);
        Assert.True(kept.Count(v => v < -85) >= 4);
    }

    [Fact]
    public void Quantiles_et_pente_theil_sen()
    {
        Assert.Equal(3.0, Stats.Quantile(new double[] { 1, 2, 3, 4, 5 }, 0.5), 9);
        Assert.Equal(4.0, Stats.Quantile(new double[] { 1, 2, 3, 4, 5 }, 0.75), 9);
        Assert.Equal(1.0, Stats.Quantile(new double[] { 1, 2, 3, 4, 5 }, 0.0), 9);
        Assert.Equal(2.2, Stats.Quantile(new double[] { 1, 2, 3, 4, 5 }, 0.3), 9);

        var t = Enumerable.Range(0, 10).Select(i => i * 0.5).ToArray();
        var y = t.Select(v => -60 - 2.0 * v).ToArray();
        y[4] = -40; // un point aberrant ne doit pas fausser la pente
        var pente = Stats.TheilSenSlope(t, y);
        Assert.NotNull(pente);
        Assert.Equal(-2.0, pente!.Value, 6);
        Assert.Null(Stats.TheilSenSlope(new double[] { 0, 0.1 }, new double[] { -60, -61 }));
    }
}
