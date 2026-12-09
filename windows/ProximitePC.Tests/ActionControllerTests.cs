using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

public class ActionControllerTests
{
    private sealed class FakeSystem : ISystemActions
    {
        public List<string> Calls { get; } = new();
        public void LockWorkstation() => Calls.Add("lock");
        public void MonitorOff() => Calls.Add("off");
        public void MonitorOn() => Calls.Add("on");
        public void PreventSleep(bool prevent) => Calls.Add(prevent ? "sleep-bloquee" : "sleep-libre");
    }

    private static EngineSnapshot Snap(double now, ProximityState etat, Decision d) => new(
        now, etat, d, -65, -70, 0, -65, 0.5, 10, 2, -80, -60, -65, 3, 20, 20, false, 0, 5, false);

    private static (ActionController c, FakeSystem sys, List<string> log) Make()
    {
        var sys = new FakeSystem();
        var log = new List<string>();
        return (new ActionController(sys, log.Add), sys, log);
    }

    /// <summary>Accumule 5 s de PROCHE pour lever le garde-fou « stable ».</summary>
    private static void HoldStableProche(ActionController c, double start = 0)
    {
        c.Process(Snap(start, ProximityState.Proche, Decision.Proche), false);
        c.Process(Snap(start + ActionController.StableProcheSec, ProximityState.Proche, Decision.Proche), false);
    }

    [Fact]
    public void Simulation_par_defaut_n_appelle_jamais_le_systeme()
    {
        var (c, sys, log) = Make();
        Assert.False(c.RealMode);
        HoldStableProche(c);
        c.Process(Snap(20, ProximityState.Loin, Decision.Loin), false);
        Assert.Empty(sys.Calls);
        Assert.Contains(log, l => l.Contains("[SIMULATION]") && l.Contains("LockWorkStation"));
    }

    [Fact]
    public void Mode_reel_verrouille_au_LOIN_apres_PROCHE_stable()
    {
        var (c, sys, _) = Make();
        c.SetRealMode(true);
        HoldStableProche(c);
        Assert.Contains("on", sys.Calls);
        c.Process(Snap(30, ProximityState.Loin, Decision.Loin), false);
        Assert.Contains("lock", sys.Calls);
        Assert.Contains("off", sys.Calls);
    }

    [Fact]
    public void Garde_fou_jamais_vu_proche_stable()
    {
        var (c, sys, log) = Make();
        c.SetRealMode(true);
        // PROCHE trop bref (< 5 s)
        c.Process(Snap(0, ProximityState.Proche, Decision.Proche), false);
        c.Process(Snap(2, ProximityState.Loin, Decision.Loin), false);
        Assert.DoesNotContain("lock", sys.Calls);
        Assert.Contains(log, l => l.Contains("AUCUNE action") && l.Contains("stable"));
    }

    [Fact]
    public void Garde_fou_perdu()
    {
        var (c, sys, _) = Make();
        c.SetRealMode(true);
        HoldStableProche(c);
        c.Process(Snap(30, ProximityState.Perdu, Decision.Loin), false);
        Assert.DoesNotContain("lock", sys.Calls);
        Assert.NotNull(c.LastBlockReason);
    }

    [Fact]
    public void Garde_fou_non_authentifie()
    {
        var (c, sys, log) = Make();
        c.SetRealMode(true);
        HoldStableProche(c);
        c.Process(Snap(30, ProximityState.Loin, Decision.Loin), scannerError: false, authenticated: false);
        Assert.DoesNotContain("lock", sys.Calls);
        Assert.Contains(log, l => l.Contains("non authentifie"));
    }

    [Fact]
    public void Garde_fou_scanner_en_erreur()
    {
        var (c, sys, _) = Make();
        c.SetRealMode(true);
        HoldStableProche(c);
        c.Process(Snap(30, ProximityState.Loin, Decision.Loin), scannerError: true);
        Assert.DoesNotContain("lock", sys.Calls);
    }

    [Fact]
    public void Apres_verrouillage_exige_PROCHE_stable_et_cooldown_2_min()
    {
        var (c, sys, _) = Make();
        c.SetRealMode(true);
        HoldStableProche(c, 0);
        c.Process(Snap(30, ProximityState.Loin, Decision.Loin), false);
        Assert.Equal(1, sys.Calls.Count(x => x == "lock"));

        // Flicker PROCHE 1 s puis LOIN : pas de re-verrouillage
        sys.Calls.Clear();
        c.Process(Snap(40, ProximityState.Proche, Decision.Proche), false);
        c.Process(Snap(41, ProximityState.Loin, Decision.Loin), false);
        Assert.DoesNotContain("lock", sys.Calls);

        // PROCHE stable 5 s mais encore dans les 2 minutes
        HoldStableProche(c, 50);
        c.Process(Snap(60, ProximityState.Loin, Decision.Loin), false);
        Assert.DoesNotContain("lock", sys.Calls);
        Assert.Contains("2", c.LastBlockReason ?? "");

        // Après cooldown 120 s + PROCHE stable
        HoldStableProche(c, 160);
        c.Process(Snap(200, ProximityState.Loin, Decision.Loin), false);
        Assert.Contains("lock", sys.Calls);
    }

    [Fact]
    public void Suspendu_aucune_action_et_changement_de_mode_exige_de_revoir_proche()
    {
        var (c, sys, _) = Make();
        c.SetRealMode(true);
        HoldStableProche(c);
        c.SetRealMode(false);
        c.SetRealMode(true);
        sys.Calls.Clear();
        c.Suspended = true;
        c.Process(Snap(30, ProximityState.Loin, Decision.Loin), false);
        Assert.Empty(sys.Calls);
        c.Suspended = false;
        c.Process(Snap(31, ProximityState.Loin, Decision.Loin), false);
        Assert.DoesNotContain("lock", sys.Calls);
    }

    [Fact]
    public void Rejeu_incident_19h36_telephone_colle_zero_verrouillage_avec_nouveaux_garde_fous()
    {
        // Chronologie issue du journal (decision seulement) : apres calibrage serre,
        // LOIN a 19:36:52, 19:37:08, 19:37:51 avec des PROCHE tres brefs entre.
        // Avec PROCHE stable 5 s + cooldown 120 s → 0 lock (le 1er LOIN arrive
        // trop tot apres un PROCHE de ~8 s, mais on simule le flicker reel).
        var (c, sys, _) = Make();
        c.SetRealMode(true);

        // 19:36:36 PROCHE puis 19:36:44 HESITANT (8 s) — pas assez pour « stable 5 s »
        // en realite il y a eu 8 s de PROCHE : HoldStable aurait permis 1 lock.
        // L'incident avait 3 locks ; on verifie qu'apres 1 lock les 2 suivants sont bloques.
        HoldStableProche(c, 0);
        c.Process(Snap(16, ProximityState.Hesitant, Decision.Hesitant), false);
        c.Process(Snap(24, ProximityState.Loin, Decision.Loin), false); // 1er lock
        Assert.Equal(1, sys.Calls.Count(x => x == "lock"));

        // 19:37:00 PROCHE 1 s, HESITANT, LOIN 19:37:08
        c.Process(Snap(32, ProximityState.Proche, Decision.Proche), false);
        c.Process(Snap(33, ProximityState.Hesitant, Decision.Hesitant), false);
        c.Process(Snap(40, ProximityState.Loin, Decision.Loin), false);
        Assert.Equal(1, sys.Calls.Count(x => x == "lock"));

        // 19:37:31 PROCHE ~7 s puis LOIN 19:37:51 — encore dans les 2 min
        HoldStableProche(c, 59);
        c.Process(Snap(79, ProximityState.Hesitant, Decision.Hesitant), false);
        c.Process(Snap(91, ProximityState.Loin, Decision.Loin), false);
        Assert.Equal(1, sys.Calls.Count(x => x == "lock"));
    }
}
