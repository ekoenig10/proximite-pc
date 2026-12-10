using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

public class ActionControllerTests
{
    private sealed class FakeSystem : ISystemActions
    {
        public List<string> Calls { get; } = new();
        public void LockWorkstation() => Calls.Add("lock");
        public void WakeDisplay() => Calls.Add("wake");
        public void SetScanPowerHold(bool hold) => Calls.Add(hold ? "hold-on" : "hold-off");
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
    public void Mode_reel_verrouille_au_LOIN_apres_PROCHE_stable_sans_eteindre_ecran()
    {
        var (c, sys, _) = Make();
        c.SetRealMode(true);
        Assert.Contains("hold-on", sys.Calls);
        HoldStableProche(c);
        Assert.Contains("wake", sys.Calls);
        sys.Calls.Clear();
        c.Process(Snap(30, ProximityState.Loin, Decision.Loin), false);
        Assert.Contains("lock", sys.Calls);
        Assert.DoesNotContain("off", sys.Calls);
        Assert.Single(sys.Calls, x => x == "lock");
    }

    [Fact]
    public void Interface_actions_n_expose_plus_MonitorOff()
    {
        Assert.Null(typeof(ISystemActions).GetMethod("MonitorOff"));
        Assert.Null(typeof(ISystemActions).GetMethod("MonitorOn"));
        Assert.NotNull(typeof(ISystemActions).GetMethod("WakeDisplay"));
        Assert.NotNull(typeof(ISystemActions).GetMethod("SetScanPowerHold"));
    }

    [Fact]
    public void Retour_PROCHE_reveille_a_la_premiere_annonce_sans_attendre_anti_rebond()
    {
        var (c, sys, log) = Make();
        c.SetRealMode(true);
        HoldStableProche(c, 0);
        c.Process(Snap(30, ProximityState.Loin, Decision.Loin), false);
        sys.Calls.Clear();
        // Immédiatement après le verrou (anti-rebond 5 s non écoulé) : 1er PROCHE → wake
        c.Process(Snap(31, ProximityState.Proche, Decision.Proche), false);
        Assert.Contains("wake", sys.Calls);
        Assert.Contains(log, l => l.Contains("réveil") || l.Contains("reveil") || l.Contains("WakeDisplay") || l.Contains("écran"));
    }

    [Fact]
    public void Mode_simulation_libere_la_demande_alimentation()
    {
        var (c, sys, _) = Make();
        c.SetRealMode(true);
        Assert.Contains("hold-on", sys.Calls);
        c.SetRealMode(false);
        Assert.Contains("hold-off", sys.Calls);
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
    public void Silence_PERDU_apres_PROCHE_stable_verrouille_meme_si_non_authentifie()
    {
        // Accord 10/12 : pas de signal = verrouillage. authenticated=false en silence (Runtime).
        var (c, sys, log) = Make();
        c.SetRealMode(true);
        HoldStableProche(c);
        c.Process(Snap(30, ProximityState.Perdu, Decision.Loin), scannerError: false, authenticated: false);
        Assert.Contains("lock", sys.Calls);
        Assert.Contains(log, l => l.Contains("LockWorkStation"));
    }

    [Fact]
    public void Garde_fou_non_authentifie_sur_LOIN_avec_etat_non_PERDU()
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
        var (c, sys, _) = Make();
        c.SetRealMode(true);

        HoldStableProche(c, 0);
        c.Process(Snap(16, ProximityState.Hesitant, Decision.Hesitant), false);
        c.Process(Snap(24, ProximityState.Loin, Decision.Loin), false); // 1er lock
        Assert.Equal(1, sys.Calls.Count(x => x == "lock"));

        c.Process(Snap(32, ProximityState.Proche, Decision.Proche), false);
        c.Process(Snap(33, ProximityState.Hesitant, Decision.Hesitant), false);
        c.Process(Snap(40, ProximityState.Loin, Decision.Loin), false);
        Assert.Equal(1, sys.Calls.Count(x => x == "lock"));

        HoldStableProche(c, 59);
        c.Process(Snap(79, ProximityState.Hesitant, Decision.Hesitant), false);
        c.Process(Snap(91, ProximityState.Loin, Decision.Loin), false);
        Assert.Equal(1, sys.Calls.Count(x => x == "lock"));
    }
}
