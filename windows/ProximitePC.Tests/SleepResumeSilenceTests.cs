using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

/// <summary>
/// Bug 1.6.2 : la durée de veille était comptée comme silence téléphone → faux LOIN à la reprise.
/// </summary>
public class SleepResumeSilenceTests
{
    private static ProximitySettings Pilot() => new()
    {
        EntreeProche = -72, SortieProche = -78, Loin = -88,
        ConfirmLoinSec = 4.5, ConfirmTendanceSec = 3, FenetreSec = 3,
        PerduApresSec = 8, PenteTendance = -1.5,
    };

    private static void EngineStableProche(ProximityEngine eng, double until = 10)
    {
        for (double t = 0; t <= until; t += 0.5)
        {
            eng.AddSample(t, -60);
            eng.Evaluate(t);
        }
        Assert.Equal(Decision.Proche, eng.Evaluate(until).Decision);
    }

    [Fact]
    public void Reprise_apres_180s_veille_avec_telephone_revu_pas_de_LOIN_silence()
    {
        var eng = new ProximityEngine(Pilot(), startTime: 0);
        EngineStableProche(eng, 10);

        // PC en veille ~180 s (aucun tick moteur) : sans correctif, silence ≈ 180 → LOIN immédiat.
        double resume = 10 + 180;
        eng.IgnoreSleepSilence(resume);

        // Téléphone revu fort peu après la reprise
        eng.AddSample(resume + 4, -44);
        var snap = eng.Evaluate(resume + 4);
        Assert.NotEqual(Decision.Loin, snap.Decision);
        Assert.True(snap.SilenceSec is null || snap.SilenceSec < Pilot().PerduApresSec);
    }

    [Fact]
    public void Reprise_puis_vrai_silence_PerduApresSec_decision_LOIN()
    {
        var eng = new ProximityEngine(Pilot(), startTime: 0);
        EngineStableProche(eng, 10);

        double resume = 10 + 180;
        eng.IgnoreSleepSilence(resume);

        EngineSnapshot? perduLoin = null;
        for (double t = resume + 0.5; t <= resume + Pilot().PerduApresSec + 2; t += 0.5)
        {
            var s = eng.Evaluate(t);
            if (s.Etat == ProximityState.Perdu && s.Decision == Decision.Loin)
            {
                perduLoin = s;
                break;
            }
        }
        Assert.NotNull(perduLoin);
        Assert.True(perduLoin!.SilenceSec >= Pilot().PerduApresSec - 0.1);
        Assert.True(perduLoin.SilenceSec < 60, "le silence ne doit pas inclure la veille");
    }

    [Fact]
    public void Sans_IgnoreSleep_silence_veille_donne_LOIN_immediat()
    {
        // Garde-fou : prouve que le scénario buggué existe sans IgnoreSleepSilence.
        var eng = new ProximityEngine(Pilot(), startTime: 0);
        EngineStableProche(eng, 10);
        var snap = eng.Evaluate(10 + 180);
        Assert.Equal(Decision.Loin, snap.Decision);
        Assert.True(snap.SilenceSec >= 100);
    }

    [Fact]
    public void Trou_2s_telephone_colle_n_est_pas_LOIN()
    {
        var s = new ProximitySettings
        {
            EntreeProche = -60, SortieProche = -66, Loin = -72,
            ConfirmLoinSec = 2, ConfirmTendanceSec = 2, FenetreSec = 3,
            PerduApresSec = 2, PenteTendance = -1.5,
        };
        var eng = new ProximityEngine(s, startTime: 0);
        for (double t = 0; t <= 8; t += 0.5)
        {
            eng.AddSample(t, -45);
            eng.Evaluate(t);
        }

        var gap = eng.Evaluate(8 + 2.3);
        Assert.NotEqual(Decision.Loin, gap.Decision);

        var perdu = eng.Evaluate(8 + ProximityEngine.MinSilenceWhenLastWasProcheSec + 0.2);
        Assert.Equal(Decision.Loin, perdu.Decision);
    }
}
