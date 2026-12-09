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
    public void Incident_22h23_trou_puis_deux_annonces_faibles_jamais_LOIN()
    {
        // Chronologie pilote : PROCHE → trou ~8 s (PERDU) → −95 → −91 → confirm aurait donné LOIN n=2.
        var eng = new ProximityEngine(PilotSettings(), startTime: 0);
        double t = 0;
        // Assis à côté du PC : signal typique collé / bureau (≥ entrée −72)
        for (; t <= 30; t += 1.0)
        {
            eng.AddSample(t, -68);
            Assert.NotEqual(Decision.Loin, eng.Evaluate(t).Decision);
        }
        Assert.Equal(Decision.Proche, eng.Evaluate(30).Decision);

        // Trou de réception 8 s (aucune annonce) — ne doit PAS remplir la confirmation LOIN
        for (t = 31; t <= 38; t += 0.5)
        {
            var gap = eng.Evaluate(t);
            Assert.NotEqual(Decision.Loin, gap.Decision);
            Assert.True(gap.Etat is ProximityState.Hesitant or ProximityState.Perdu or ProximityState.Proche);
        }
        var perdu = eng.Evaluate(38.5);
        Assert.Equal(ProximityState.Perdu, perdu.Etat);
        Assert.NotEqual(Decision.Loin, perdu.Decision);

        // Reprise : 1 annonce −95 puis 1 annonce −91 (n=2, p75≈−93) — JAMAIS LOIN
        eng.AddSample(39.0, -95);
        Assert.NotEqual(Decision.Loin, eng.Evaluate(39.0).Decision);
        eng.AddSample(42.0, -91);
        for (t = 42.0; t <= 50; t += 0.5)
        {
            var snap = eng.Evaluate(t);
            Assert.False(snap.Decision == Decision.Loin || snap.Etat == ProximityState.Loin,
                $"faux LOIN à t={t:0.0} n={snap.AnnoncesFenetre} confirm={snap.ConfirmEcoule:0.0}/{snap.ConfirmRequis:0.0}");
        }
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
    public void Trou_reception_gele_et_raz_la_confirmation_LOIN()
    {
        var eng = new ProximityEngine(PilotSettings(), startTime: 0);
        for (double t = 0; t <= 5; t += 0.5)
        {
            eng.AddSample(t, -65);
            eng.Evaluate(t);
        }
        // Début de descente dense (fenêtre fiable)
        for (double t = 5.5; t <= 12; t += 0.4)
        {
            eng.AddSample(t, -92);
            eng.Evaluate(t);
        }
        var mid = eng.Evaluate(12);
        Assert.True(mid.SousLoin || mid.ConfirmEcoule > 0 || mid.Decision == Decision.Loin,
            $"attendu sousLoin/confirm, got sous={mid.SousLoin} confirm={mid.ConfirmEcoule} d={mid.Decision}");

        // Trou > 1,5 s sans annonce → RAZ confirmation
        var afterGap = eng.Evaluate(14.0);
        Assert.Equal(0, afterGap.ConfirmEcoule);
        Assert.NotEqual(Decision.Loin, afterGap.Decision);
    }
}
