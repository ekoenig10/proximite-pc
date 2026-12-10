using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

/// <summary>
/// Accord Enzo 10/12 16:44 : signal loin OU pas de signal = verrouillage.
/// Reproduit le cas réel 16:34 (intermittent) et 16:44 (silence BT coupé).
/// </summary>
public class LoinIntermittentEtSilenceTests
{
    private static ProximitySettings Pilot() => new()
    {
        EntreeProche = -72, SortieProche = -78, Loin = -88,
        ConfirmLoinSec = 4.5, ConfirmTendanceSec = 3, FenetreSec = 3,
        PerduApresSec = 8, PenteTendance = -1.5,
    };

    private sealed class FakeSystem : ISystemActions
    {
        public List<string> Calls { get; } = new();
        public void LockWorkstation() => Calls.Add("lock");
        public void WakeDisplay() => Calls.Add("wake");
        public void SetScanPowerHold(bool hold) => Calls.Add(hold ? "hold-on" : "hold-off");
    }

    private static void HoldStableProche(ActionController c, double start = 0)
    {
        c.Process(Snap(start, ProximityState.Proche, Decision.Proche), false);
        c.Process(Snap(start + ActionController.StableProcheSec, ProximityState.Proche, Decision.Proche), false);
    }

    private static EngineSnapshot Snap(double now, ProximityState etat, Decision d, double? silence = null) => new(
        now, etat, d, -65, -70, 0, -65, silence ?? 0.5, 10, 2, -80, -60, -65, 3, 20, 20, false, 0, 5, false);

    /// <summary>PROCHE stable ~10 s dans le moteur (pour _lastProcheT / seenClose côté contrôleur).</summary>
    private static void EngineStableProche(ProximityEngine eng, double until = 10)
    {
        for (double t = 0; t <= until; t += 0.5)
        {
            eng.AddSample(t, -60);
            eng.Evaluate(t);
        }
        Assert.Equal(Decision.Proche, eng.Evaluate(until).Decision);
    }

    /// <summary>
    /// Cas réel 16:34:40–16:35:58 : RSSI médian ≈ −92 (−100…−76), écarts 0,14…6,8 s
    /// (12 trous &gt; 2 s). Ancien moteur restait Hésitant (IsLoinWindowReliable).
    /// </summary>
    [Fact]
    public void Reproduction_16h34_signal_intermittent_faible_decision_LOIN_et_verrouillage_reel()
    {
        var eng = new ProximityEngine(Pilot(), startTime: 0);
        EngineStableProche(eng, 10);

        // Séquence approximative : densités courtes + trous 2–6,8 s, RSSI autour de −92.
        var gaps = new[] { 0.14, 0.2, 0.3, 2.1, 0.15, 3.5, 0.14, 2.8, 0.2, 6.8, 0.14, 2.2, 0.3, 4.0, 0.15, 2.5, 0.2, 0.4, 3.0, 0.14 };
        var rssiCycle = new[] { -92.0, -100, -88, -95, -76, -93, -91, -97, -85, -94, -90, -98, -89, -92, -96 };
        double t = 10.5;
        int i = 0;
        double? loinAt = null;
        while (t <= 10.5 + 80)
        {
            double rssi = rssiCycle[i % rssiCycle.Length];
            eng.AddSample(t, rssi);
            var snap = eng.Evaluate(t);
            if (loinAt is null && snap.Decision == Decision.Loin)
                loinAt = t;
            double gap = gaps[i % gaps.Length];
            // Évaluer aussi pendant les trous (tick UI) sans remettre à zéro.
            for (double g = 0.5; g < gap && loinAt is null; g += 0.5)
            {
                var mid = eng.Evaluate(t + g);
                if (mid.Decision == Decision.Loin)
                    loinAt = t + g;
            }
            t += gap;
            i++;
            if (loinAt is not null) break;
        }

        Assert.NotNull(loinAt);
        Assert.True(loinAt!.Value - 10.5 >= Pilot().ConfirmLoinSec - 0.2,
            $"LOIN trop tôt à {loinAt:0.0} (confirm={Pilot().ConfirmLoinSec})");

        var sys = new FakeSystem();
        var log = new List<string>();
        var ctrl = new ActionController(sys, log.Add);
        ctrl.SetRealMode(true);
        HoldStableProche(ctrl, 0);
        sys.Calls.Clear();
        var final = eng.Evaluate(loinAt.Value);
        ctrl.Process(final, scannerError: false, authenticated: true);
        Assert.Equal(Decision.Loin, final.Decision);
        Assert.Contains("lock", sys.Calls);
        Assert.Contains(log, l => l.Contains("LockWorkStation") && !l.Contains("[SIMULATION]"));
    }

    [Fact]
    public void Silence_complet_apres_PROCHE_decision_LOIN_verrouille_en_reel_pas_en_simulation()
    {
        var eng = new ProximityEngine(Pilot(), startTime: 0);
        EngineStableProche(eng, 10);

        // Aucune annonce authentifiée ; d'éventuels non-PXK1 n'entrent jamais dans le moteur.
        EngineSnapshot? perduLoin = null;
        for (double t = 10.5; t <= 25; t += 0.5)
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
        Assert.Contains("silence", perduLoin.RaisonLoin ?? "", StringComparison.OrdinalIgnoreCase);

        // Mode réel
        var sysReal = new FakeSystem();
        var logReal = new List<string>();
        var cReal = new ActionController(sysReal, logReal.Add);
        cReal.SetRealMode(true);
        HoldStableProche(cReal, 0);
        sysReal.Calls.Clear();
        // Silence : authenticated=false (comme ProximityRuntime après PerduApresSec)
        cReal.Process(perduLoin, scannerError: false, authenticated: false);
        Assert.Contains("lock", sysReal.Calls);
        Assert.Contains(logReal, l => l.Contains("verrouillage autorisé") && l.Contains("LockWorkStation"));

        // Simulation : journal [SIMULATION], pas d'appel système
        var sysSim = new FakeSystem();
        var logSim = new List<string>();
        var cSim = new ActionController(sysSim, logSim.Add);
        Assert.False(cSim.RealMode);
        HoldStableProche(cSim, 0);
        cSim.Process(perduLoin with { Now = 40 }, scannerError: false, authenticated: false);
        Assert.Empty(sysSim.Calls);
        Assert.Contains(logSim, l => l.Contains("[SIMULATION]") && l.Contains("LockWorkStation"));
    }

    [Fact]
    public void Pas_de_faux_verrouillage_proche_avec_trous_courts()
    {
        var eng = new ProximityEngine(Pilot(), startTime: 0);
        for (double t = 0; t <= 40;)
        {
            eng.AddSample(t, -55);
            Assert.NotEqual(Decision.Loin, eng.Evaluate(t).Decision);
            // Trous courts &lt; PerduApresSec, signal toujours fort
            t += 1.2;
            for (double g = 0.5; g < 1.2; g += 0.5)
                Assert.NotEqual(Decision.Loin, eng.Evaluate(t - 1.2 + g).Decision);
        }
        Assert.Equal(Decision.Proche, eng.Evaluate(40).Decision);
    }

    [Fact]
    public void Annonce_forte_isolee_pendant_eloignement_ne_raz_pas_si_p75_sous_Loin()
    {
        var eng = new ProximityEngine(Pilot(), startTime: 0);
        EngineStableProche(eng, 8);
        // Descente faible dense puis une pointe −60 isolée au milieu de la confirmation
        for (double t = 8.5; t <= 12; t += 0.4)
        {
            eng.AddSample(t, -94);
            eng.Evaluate(t);
        }
        var before = eng.Evaluate(12);
        Assert.True(before.SousLoin || before.ConfirmEcoule > 0 || before.Decision == Decision.Loin);

        eng.AddSample(12.2, -60); // pic isolé ≥ entrée
        var afterSpike = eng.Evaluate(12.2);
        // p75 de la fenêtre ConfirmLoinSec reste sous Loin → confirmation non annulée / pas PROCHE
        Assert.NotEqual(Decision.Proche, afterSpike.Decision);

        for (double t = 12.6; t <= 20; t += 0.4)
        {
            eng.AddSample(t, -94);
            if (eng.Evaluate(t).Decision == Decision.Loin)
                return;
        }
        Assert.Equal(Decision.Loin, eng.Evaluate(20).Decision);
    }

    [Fact]
    public void Demarrage_sans_jamais_vu_PROCHE_ne_verrouille_pas_sur_silence()
    {
        var eng = new ProximityEngine(Pilot(), startTime: 0);
        var s = eng.Evaluate(20);
        Assert.Equal(ProximityState.Perdu, s.Etat);
        Assert.NotEqual(Decision.Loin, s.Decision);

        var sys = new FakeSystem();
        var c = new ActionController(sys, _ => { });
        c.SetRealMode(true);
        c.Process(Snap(20, ProximityState.Perdu, Decision.Loin, silence: 20), false, authenticated: false);
        Assert.DoesNotContain("lock", sys.Calls);
        Assert.False(c.SeenClose);
    }

    [Fact]
    public void Scanner_en_erreur_ne_verrouille_pas_meme_sur_silence_LOIN()
    {
        var sys = new FakeSystem();
        var log = new List<string>();
        var c = new ActionController(sys, log.Add);
        c.SetRealMode(true);
        HoldStableProche(c, 0);
        sys.Calls.Clear();
        c.Process(Snap(30, ProximityState.Perdu, Decision.Loin, silence: 10), scannerError: true, authenticated: false);
        Assert.DoesNotContain("lock", sys.Calls);
        Assert.Contains(log, l => l.Contains("scanner", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Retour_PROCHE_stable_apres_LOIN_et_signal_entre_Loin_et_Sortie_reste_hors_PROCHE()
    {
        var eng = new ProximityEngine(Pilot(), startTime: 0);
        EngineStableProche(eng, 8);
        for (double t = 8.5; t <= 20; t += 0.4)
        {
            eng.AddSample(t, -95);
            eng.Evaluate(t);
        }
        Assert.Equal(Decision.Loin, eng.Evaluate(20).Decision);

        // Juste au-dessus de Loin (−88) mais sous SortieProche (−78) → pas PROCHE
        Decision mid = Decision.Loin;
        for (double t = 20.5; t <= 30; t += 0.5)
        {
            eng.AddSample(t, -85);
            var s = eng.Evaluate(t);
            Assert.NotEqual(Decision.Proche, s.Decision);
            mid = s.Decision;
        }
        Assert.Equal(Decision.Loin, mid); // hystérésis LOIN tant que pas ≥ entrée

        // Retour franc ≥ entrée (plusieurs annonces pour que p75 fenêtre ≥ entrée)
        for (double t = 31; t <= 34; t += 0.5)
        {
            eng.AddSample(t, -60);
            eng.Evaluate(t);
        }
        Assert.Equal(Decision.Proche, eng.Evaluate(34).Decision);
        Assert.Equal(ProximityState.Proche, eng.Evaluate(34).Etat);

        var sys = new FakeSystem();
        var c = new ActionController(sys, _ => { });
        c.SetRealMode(true);
        // Après un verrouillage simulé : SeenClose remis à false
        HoldStableProche(c, 0);
        c.Process(Snap(20, ProximityState.Loin, Decision.Loin), false);
        Assert.Contains("lock", sys.Calls);
        Assert.False(c.SeenClose);
        HoldStableProche(c, 30);
        Assert.True(c.SeenClose);
    }
}
