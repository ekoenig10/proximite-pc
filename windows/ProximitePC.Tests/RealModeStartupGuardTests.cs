using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

/// <summary>
/// Garde-fou démarrage / mode réel : pas de verrouillage tant que le téléphone
/// n'a pas été vu PROCHE stable une fois (après lancement ou après un lock).
/// </summary>
public class RealModeStartupGuardTests
{
    private sealed class FakeSystem : ISystemActions
    {
        public List<string> Calls { get; } = new();
        public void LockWorkstation() => Calls.Add("lock");
        public void WakeDisplay() => Calls.Add("wake");
        public void SetScanPowerHold(bool hold) => Calls.Add(hold ? "hold-on" : "hold-off");
    }

    private static EngineSnapshot Snap(double now, ProximityState etat, Decision d, double silence = 0) => new(
        now, etat, d, -65, -70, 0, -65, 0.5, 10, 2, -80, -60, -65, 3, 20, 20, false, silence, 5, false);

    private static void HoldStableProche(ActionController c, double start = 0)
    {
        c.Process(Snap(start, ProximityState.Proche, Decision.Proche), false);
        c.Process(Snap(start + ActionController.StableProcheSec, ProximityState.Proche, Decision.Proche), false);
    }

    [Fact]
    public void a_Lancement_mode_reel_telephone_absent_ou_loin_ne_verrouille_pas()
    {
        var sys = new FakeSystem();
        var c = new ActionController(sys, _ => { });
        c.SetRealMode(true);
        Assert.False(c.SeenClose);

        // Silence / perdu dès le démarrage
        c.Process(Snap(10, ProximityState.Perdu, Decision.Loin, silence: 10), false, authenticated: false);
        Assert.DoesNotContain("lock", sys.Calls);

        // Signal faible / loin sans PROCHE stable préalable
        c.Process(Snap(20, ProximityState.Loin, Decision.Loin), false, authenticated: true);
        Assert.DoesNotContain("lock", sys.Calls);
        Assert.Contains("stable", c.LastBlockReason ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void b_Apres_verrouillage_pas_de_re_verrouillage_sans_PROCHE_revu()
    {
        var sys = new FakeSystem();
        var c = new ActionController(sys, _ => { });
        c.SetRealMode(true);
        HoldStableProche(c, 0);
        c.Process(Snap(30, ProximityState.Loin, Decision.Loin), false);
        Assert.Contains("lock", sys.Calls);
        Assert.False(c.SeenClose);

        sys.Calls.Clear();
        // Changer de décision puis revenir LOIN (sinon Process ignore le même Decision).
        c.Process(Snap(35, ProximityState.Hesitant, Decision.Hesitant), false);
        c.Process(Snap(40, ProximityState.Loin, Decision.Loin), false);
        Assert.DoesNotContain("lock", sys.Calls);
        Assert.False(c.SeenClose);
        Assert.Contains("stable", c.LastBlockReason ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void c_Erreur_scanner_BLE_au_demarrage_ne_verrouille_pas()
    {
        var sys = new FakeSystem();
        var c = new ActionController(sys, _ => { });
        c.SetRealMode(true);
        // Même après un faux positif de PROCHE trop court + scanner KO
        c.Process(Snap(0, ProximityState.Proche, Decision.Proche), scannerError: true);
        c.Process(Snap(2, ProximityState.Loin, Decision.Loin), scannerError: true);
        Assert.DoesNotContain("lock", sys.Calls);

        HoldStableProche(c, 10);
        c.Process(Snap(30, ProximityState.Loin, Decision.Loin), scannerError: true);
        Assert.DoesNotContain("lock", sys.Calls);
    }

    [Fact]
    public void d_Redemarrage_mode_reel_telephone_loin_ne_verrouille_pas_immediatement()
    {
        // Nouveau contrôleur = nouveau processus (SeenClose = false)
        var sys = new FakeSystem();
        var c = new ActionController(sys, _ => { });
        c.SetRealMode(true); // comme ModeReel=true au boot
        Assert.False(c.SeenClose);
        c.Process(Snap(1, ProximityState.Loin, Decision.Loin), false, authenticated: true);
        c.Process(Snap(5, ProximityState.Perdu, Decision.Loin, silence: 8), false, authenticated: false);
        Assert.DoesNotContain("lock", sys.Calls);
    }
}
