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

    [Fact]
    public void Simulation_par_defaut_n_appelle_jamais_le_systeme()
    {
        var (c, sys, log) = Make();
        Assert.False(c.RealMode);
        c.Process(Snap(0, ProximityState.Proche, Decision.Proche), false);
        c.Process(Snap(20, ProximityState.Loin, Decision.Loin), false);
        Assert.Empty(sys.Calls);
        Assert.Contains(log, l => l.Contains("[SIMULATION]") && l.Contains("LockWorkStation"));
    }

    [Fact]
    public void Mode_reel_verrouille_au_LOIN_apres_avoir_vu_PROCHE()
    {
        var (c, sys, _) = Make();
        c.SetRealMode(true);
        c.Process(Snap(0, ProximityState.Proche, Decision.Proche), false);
        Assert.Contains("on", sys.Calls);
        Assert.Contains("sleep-bloquee", sys.Calls);
        c.Process(Snap(30, ProximityState.Loin, Decision.Loin), false);
        Assert.Contains("lock", sys.Calls);
        Assert.Contains("off", sys.Calls);
        Assert.Contains("sleep-libre", sys.Calls);
    }

    [Fact]
    public void Garde_fou_jamais_vu_proche()
    {
        var (c, sys, log) = Make();
        c.SetRealMode(true);
        c.Process(Snap(0, ProximityState.Loin, Decision.Loin), false);
        Assert.DoesNotContain("lock", sys.Calls);
        Assert.Contains(log, l => l.Contains("AUCUNE action") && l.Contains("jamais vu PROCHE"));
    }

    [Fact]
    public void Garde_fou_perdu()
    {
        var (c, sys, _) = Make();
        c.SetRealMode(true);
        c.Process(Snap(0, ProximityState.Proche, Decision.Proche), false);
        c.Process(Snap(30, ProximityState.Perdu, Decision.Loin), false);
        Assert.DoesNotContain("lock", sys.Calls);
        Assert.NotNull(c.LastBlockReason);
    }

    [Fact]
    public void Garde_fou_scanner_en_erreur_puis_reprise()
    {
        var (c, sys, _) = Make();
        c.SetRealMode(true);
        c.Process(Snap(0, ProximityState.Proche, Decision.Proche), false);
        c.Process(Snap(30, ProximityState.Loin, Decision.Loin), scannerError: true);
        Assert.DoesNotContain("lock", sys.Calls);
        // le scanner revient : la decision LOIN toujours valable est appliquee
        c.Process(Snap(31, ProximityState.Loin, Decision.Loin), scannerError: false);
        Assert.Contains("lock", sys.Calls);
    }

    [Fact]
    public void Suspendu_aucune_action_et_changement_de_mode_exige_de_revoir_proche()
    {
        var (c, sys, _) = Make();
        c.SetRealMode(true);
        c.Process(Snap(0, ProximityState.Proche, Decision.Proche), false);
        c.SetRealMode(false);
        c.SetRealMode(true);
        sys.Calls.Clear();
        c.Suspended = true;
        c.Process(Snap(30, ProximityState.Loin, Decision.Loin), false);
        Assert.Empty(sys.Calls);
        c.Suspended = false;
        c.Process(Snap(31, ProximityState.Loin, Decision.Loin), false);
        Assert.DoesNotContain("lock", sys.Calls); // plus vu PROCHE depuis le changement de mode
    }
}
