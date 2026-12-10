using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

/// <summary>
/// Rejeu incident 22:21–22:24 (faux LOIN assis) + vrai départ + retour rapide.
/// </summary>
public class AntiFalseLoinTests
{
    private static ProximitySettings PilotSettings() => new()
    {
        EntreeProche = -72, SortieProche = -78, Loin = -88,
        ConfirmLoinSec = 4.5, ConfirmTendanceSec = 3, FenetreSec = 3,
        PerduApresSec = 8, PenteTendance = -1.5,
    };

    [Fact]
    public void Incident_22h23_trou_8s_apres_PROCHE_devient_LOIN_par_silence()
    {
        // Ancien anti-faux-LOIN : trou ≠ LOIN. Accord 10/12 : silence ≥ PerduApresSec = LOIN.
        var eng = new ProximityEngine(PilotSettings(), startTime: 0);
        double t = 0;
        for (; t <= 30; t += 1.0)
        {
            eng.AddSample(t, -68);
            Assert.NotEqual(Decision.Loin, eng.Evaluate(t).Decision);
        }
        Assert.Equal(Decision.Proche, eng.Evaluate(30).Decision);

        EngineSnapshot? perduLoin = null;
        for (t = 31; t <= 40; t += 0.5)
        {
            var gap = eng.Evaluate(t);
            if (gap.Etat == ProximityState.Perdu && gap.Decision == Decision.Loin)
            {
                perduLoin = gap;
                break;
            }
        }
        Assert.NotNull(perduLoin);
        Assert.True(perduLoin!.SilenceSec >= PilotSettings().PerduApresSec - 0.1);
    }

    [Fact]
    public void Vrai_depart_descente_continue_moins_65_a_moins_92_produit_LOIN()
    {
        var eng = new ProximityEngine(PilotSettings(), startTime: 0);
        // Plateau PROCHE
        for (double t = 0; t <= 8; t += 0.5)
        {
            eng.AddSample(t, -65);
            eng.Evaluate(t);
        }
        Assert.Equal(Decision.Proche, eng.Evaluate(8).Decision);

        double? loinAt = null;
        for (double t = 8.5; t <= 30; t += 0.4)
        {
            // Descente franche −65 → −92 sur ~6 s, puis plateau faible (≥ 6 annonces, pas de trou)
            double rssi = -65 - (t - 8.0) * (27.0 / 6.0);
            if (rssi < -92) rssi = -92;
            eng.AddSample(t, rssi);
            var s = eng.Evaluate(t);
            if (s.Decision == Decision.Loin)
            {
                loinAt = t - 8.0;
                break;
            }
        }
        Assert.NotNull(loinAt);
        Assert.InRange(loinAt!.Value, 4.0, 18.0);
    }

    [Fact]
    public void Retour_PROCHE_sur_une_ou_deux_annonces_authentifiees()
    {
        var eng = new ProximityEngine(PilotSettings(), startTime: 0);
        for (double t = 0; t <= 10; t += 0.5)
        {
            eng.AddSample(t, -95);
            eng.Evaluate(t);
        }
        Assert.Equal(Decision.Loin, eng.Evaluate(10).Decision);

        eng.AddSample(11.0, -60);
        var one = eng.Evaluate(11.0);
        // 1re annonce au-dessus de l'entrée suffit (quasi immédiat)
        Assert.Equal(Decision.Proche, one.Decision);
        Assert.Equal(ProximityState.Proche, one.Etat);
    }

    [Fact]
    public void Trou_reception_ne_raz_pas_la_confirmation_LOIN()
    {
        var eng = new ProximityEngine(PilotSettings(), startTime: 0);
        for (double t = 0; t <= 5; t += 0.5)
        {
            eng.AddSample(t, -65);
            eng.Evaluate(t);
        }
        for (double t = 5.5; t <= 12; t += 0.4)
        {
            eng.AddSample(t, -92);
            eng.Evaluate(t);
        }
        var mid = eng.Evaluate(12);
        Assert.True(mid.SousLoin || mid.ConfirmEcoule > 0 || mid.Decision == Decision.Loin,
            $"attendu sousLoin/confirm, got sous={mid.SousLoin} confirm={mid.ConfirmEcoule} d={mid.Decision}");

        // Trou > 1,5 s : confirmation conservée (pas RAZ) ; peut déjà être LOIN.
        var afterGap = eng.Evaluate(14.0);
        Assert.True(afterGap.ConfirmEcoule > 0 || afterGap.Decision == Decision.Loin,
            $"confirm perdue après trou : confirm={afterGap.ConfirmEcoule} d={afterGap.Decision}");
    }
}
