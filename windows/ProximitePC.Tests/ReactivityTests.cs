using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

public class ReactivityTests
{
    private static ProximitySettings FastSettings() => new()
    {
        EntreeProche = -72, SortieProche = -78, Loin = -88,
        ConfirmLoinSec = 4.5, ConfirmTendanceSec = 3, FenetreSec = 3,
    };

    [Fact]
    public void Retour_PROCHE_rapide_2_annonces_en_moins_de_2s()
    {
        var eng = new ProximityEngine(FastSettings(), startTime: 0);
        // Depart : signal faible → LOIN
        for (double t = 0; t <= 8; t += 0.5)
        {
            eng.AddSample(t, -95);
            eng.Evaluate(t);
        }
        Assert.Equal(Decision.Loin, eng.Evaluate(8).Decision);

        // Deux annonces fortes en < 2 s
        eng.AddSample(9.0, -60);
        eng.Evaluate(9.0);
        eng.AddSample(9.4, -61);
        var snap = eng.Evaluate(9.4);
        Assert.Equal(Decision.Proche, snap.Decision);
        Assert.Equal(ProximityState.Proche, snap.Etat);
    }

    [Fact]
    public void Confirmation_LOIN_entre_4_et_5_secondes()
    {
        var eng = new ProximityEngine(FastSettings(), startTime: 0);
        for (double t = 0; t <= 4; t += 0.25)
        {
            eng.AddSample(t, -60);
            eng.Evaluate(t);
        }
        Assert.Equal(Decision.Proche, eng.Evaluate(4).Decision);

        double? loinAt = null;
        for (double t = 4.25; t <= 12; t += 0.25)
        {
            eng.AddSample(t, -95);
            var s = eng.Evaluate(t);
            if (s.Decision == Decision.Loin)
            {
                loinAt = t - 4.0; // delai depuis le debut du depart
                break;
            }
        }
        Assert.NotNull(loinAt);
        Assert.InRange(loinAt!.Value, 4.0, 5.5);
    }

    [Fact]
    public void Jamais_LOIN_sur_signal_2m_typique_moins_72_a_moins_80()
    {
        var eng = new ProximityEngine(FastSettings(), startTime: 0);
        int loin = 0;
        for (double t = 0; t <= 30; t += 0.3)
        {
            double rssi = -74 + Math.Sin(t) * 3; // autour de -74, creux ~-77
            eng.AddSample(t, rssi);
            if (eng.Evaluate(t).Decision == Decision.Loin) loin++;
        }
        Assert.Equal(0, loin);
    }
}
