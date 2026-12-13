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
        public void DismissLockCurtain() => Calls.Add("dismiss-curtain");
        public void ReleaseSoftLock() => Calls.Add("release-soft-lock");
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
    public void Constructeur_prend_la_demande_alimentation_scan()
    {
        var (c, sys, log) = Make();
        Assert.Contains("hold-on", sys.Calls);
        Assert.Contains(log, l => l.Contains("actions proximité", StringComparison.OrdinalIgnoreCase)
            || l.Contains("verrou logiciel", StringComparison.Ordinal));
        _ = c;
    }

    [Fact]
    public void Verrouille_au_LOIN_apres_PROCHE_stable_sans_eteindre_ecran()
    {
        var (c, sys, _) = Make();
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
        Assert.NotNull(typeof(ISystemActions).GetMethod("DismissLockCurtain"));
        Assert.NotNull(typeof(ISystemActions).GetMethod("SetScanPowerHold"));
    }

    [Fact]
    public void WakeDisplayForUnlock_leve_le_rideau_pas_seulement_le_nudge_souris()
    {
        var (c, sys, _) = Make();
        sys.Calls.Clear();
        c.WakeDisplayForUnlock();
        Assert.Contains("dismiss-curtain", sys.Calls);
        Assert.DoesNotContain("wake", sys.Calls);
    }

    [Fact]
    public void Retour_PROCHE_reveille_a_la_premiere_annonce_sans_attendre_anti_rebond()
    {
        var (c, sys, log) = Make();
        HoldStableProche(c, 0);
        c.Process(Snap(30, ProximityState.Loin, Decision.Loin), false);
        sys.Calls.Clear();
        c.Process(Snap(31, ProximityState.Proche, Decision.Proche), false);
        Assert.Contains("wake", sys.Calls);
        Assert.Contains("release-soft-lock", sys.Calls);
        Assert.Contains(log, l => l.Contains("réveil") || l.Contains("reveil") || l.Contains("WakeDisplay") || l.Contains("écran"));
    }

    [Fact]
    public void Shutdown_libere_la_demande_alimentation()
    {
        var (c, sys, _) = Make();
        Assert.Contains("hold-on", sys.Calls);
        c.Shutdown();
        Assert.Contains("hold-off", sys.Calls);
    }

    [Fact]
    public void Garde_fou_jamais_vu_proche_stable()
    {
        var (c, sys, log) = Make();
        c.Process(Snap(0, ProximityState.Proche, Decision.Proche), false);
        c.Process(Snap(2, ProximityState.Loin, Decision.Loin), false);
        Assert.DoesNotContain("lock", sys.Calls);
        Assert.Contains(log, l => l.Contains("AUCUNE action") && l.Contains("stable"));
    }

    [Fact]
    public void Silence_PERDU_apres_PROCHE_stable_verrouille_meme_si_non_authentifie()
    {
        var (c, sys, log) = Make();
        HoldStableProche(c);
        c.Process(Snap(30, ProximityState.Perdu, Decision.Loin), scannerError: false, authenticated: false);
        Assert.Contains("lock", sys.Calls);
        Assert.Contains(log, l => l.Contains("verrou logiciel"));
    }

    [Fact]
    public void Garde_fou_non_authentifie_sur_LOIN_avec_etat_non_PERDU()
    {
        var (c, sys, log) = Make();
        HoldStableProche(c);
        c.Process(Snap(30, ProximityState.Loin, Decision.Loin), scannerError: false, authenticated: false);
        Assert.DoesNotContain("lock", sys.Calls);
        Assert.Contains(log, l => l.Contains("non authentifie"));
    }

    [Fact]
    public void Garde_fou_scanner_en_erreur()
    {
        var (c, sys, _) = Make();
        HoldStableProche(c);
        c.Process(Snap(30, ProximityState.Loin, Decision.Loin), scannerError: true);
        Assert.DoesNotContain("lock", sys.Calls);
    }

    [Fact]
    public void Apres_verrouillage_exige_PROCHE_stable_et_cooldown()
    {
        var (c, sys, _) = Make();
        HoldStableProche(c, 0);
        c.Process(Snap(30, ProximityState.Loin, Decision.Loin), false);
        Assert.Equal(1, sys.Calls.Count(x => x == "lock"));

        sys.Calls.Clear();
        // Retour trop bref : pas de PROCHE stable → pas de 2e verrou.
        c.Process(Snap(32, ProximityState.Proche, Decision.Proche), false);
        c.Process(Snap(33, ProximityState.Loin, Decision.Loin), false);
        Assert.DoesNotContain("lock", sys.Calls);

        // PROCHE stable OK mais encore dans le cooldown MinLockIntervalSec.
        HoldStableProche(c, 34);
        c.Process(Snap(40, ProximityState.Loin, Decision.Loin), false);
        Assert.DoesNotContain("lock", sys.Calls);
        Assert.Contains($"{ActionController.MinLockIntervalSec:0}", c.LastBlockReason ?? "");

        // Après cooldown : nouveau verrou autorisé.
        HoldStableProche(c, 50);
        c.Process(Snap(50 + ActionController.MinLockIntervalSec, ProximityState.Loin, Decision.Loin), false);
        Assert.Contains("lock", sys.Calls);
    }

    [Fact]
    public void Suspendu_aucune_action()
    {
        var (c, sys, _) = Make();
        HoldStableProche(c);
        sys.Calls.Clear();
        c.Suspended = true;
        c.Process(Snap(30, ProximityState.Loin, Decision.Loin), false);
        Assert.Empty(sys.Calls);
        c.Suspended = false;
        // SeenClose encore vrai mais _lastDecision peut bloquer : forcer transition
        c.Process(Snap(31, ProximityState.Hesitant, Decision.Hesitant), false);
        c.Process(Snap(32, ProximityState.Loin, Decision.Loin), false);
        Assert.Contains("lock", sys.Calls);
    }

    [Fact]
    public void Rejeu_incident_19h36_telephone_colle_pas_de_verrou_sans_stable_ni_dans_cooldown()
    {
        var (c, sys, _) = Make();

        HoldStableProche(c, 0);
        c.Process(Snap(16, ProximityState.Hesitant, Decision.Hesitant), false);
        c.Process(Snap(24, ProximityState.Loin, Decision.Loin), false);
        Assert.Equal(1, sys.Calls.Count(x => x == "lock"));

        // Retour sans PROCHE stable : pas de 2e verrou.
        c.Process(Snap(32, ProximityState.Proche, Decision.Proche), false);
        c.Process(Snap(33, ProximityState.Hesitant, Decision.Hesitant), false);
        c.Process(Snap(36, ProximityState.Loin, Decision.Loin), false);
        Assert.Equal(1, sys.Calls.Count(x => x == "lock"));

        // Stable OK mais encore dans les 15 s de cooldown.
        HoldStableProche(c, 37);
        c.Process(Snap(38, ProximityState.Hesitant, Decision.Hesitant), false);
        c.Process(Snap(39, ProximityState.Loin, Decision.Loin), false);
        Assert.Equal(1, sys.Calls.Count(x => x == "lock"));
    }

    [Fact]
    public void Journal_ne_contient_jamais_prefixe_SIMULATION()
    {
        var (c, sys, log) = Make();
        HoldStableProche(c);
        c.Process(Snap(30, ProximityState.Loin, Decision.Loin), false);
        Assert.Contains("lock", sys.Calls);
        Assert.DoesNotContain(log, l => l.Contains("[SIMULATION]", StringComparison.Ordinal));
    }
}
