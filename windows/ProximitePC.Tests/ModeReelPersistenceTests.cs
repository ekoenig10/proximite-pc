using ProximitePC.Ble;
using ProximitePC.Engine;
using ProximitePC.Services;
using Xunit;

namespace ProximitePC.Tests;

public class ModeReelPersistenceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "proximitepc-modereel-" + Guid.NewGuid().ToString("N"));

    public ModeReelPersistenceTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* temp */ }
    }

    [Fact]
    public void Defaut_ModeReel_true()
    {
        Assert.True(new ProximitySettings().ModeReel);
    }

    [Fact]
    public void Json_sans_cle_ModeReel_charge_true()
    {
        var path = Path.Combine(_dir, "ancien.json");
        File.WriteAllText(path, """
            {
              "EntreeProche": -72,
              "SortieProche": -78,
              "Loin": -88,
              "ConfirmLoinSec": 4.5,
              "ConfirmTendanceSec": 3,
              "FenetreSec": 3,
              "PerduApresSec": 8,
              "PenteTendance": -1.5,
              "ApkUrl": "",
              "GraphAutoScale": true,
              "Theme": "Dark",
              "JournalLevel": "Detailed",
              "JournalLevelUserChosen": true,
              "GithubOwner": "",
              "GithubRepo": "",
              "AutoUpdate": true
            }
            """);
        Assert.True(SettingsStore.Load(path).ModeReel);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Aller_retour_ModeReel(bool value)
    {
        var path = Path.Combine(_dir, $"mr-{value}.json");
        var s = new ProximitySettings { ModeReel = value, JournalLevelUserChosen = true };
        SettingsStore.Save(s, path);
        var text = File.ReadAllText(path);
        Assert.Contains("ModeReel", text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(value, SettingsStore.Load(path).ModeReel);
    }

    [Fact]
    public void CreateDefaultPreservingMeta_conserve_ModeReel()
    {
        var cur = new ProximitySettings { ModeReel = false, AutoUpdate = false };
        Assert.False(SettingsUiService.CreateDefaultPreservingMeta(cur).ModeReel);
    }

    [Fact]
    public void SuspendController_ne_modifie_pas_ModeReel_ni_RealMode_runtime_au_dela_de_Suspended()
    {
        var ble = new FakeBle();
        using var j = new Journal(Path.Combine(_dir, "j"));
        var settings = new ProximitySettings { ModeReel = true, JournalLevelUserChosen = true };
        var rt = new ProximityRuntime(ble, j, settings, new PxkVerifier(null));
        rt.Controller.SetRealMode(true);
        Assert.True(rt.Controller.RealMode);
        Assert.True(settings.ModeReel);

        rt.SuspendController(true);
        Assert.True(rt.Controller.Suspended);
        Assert.True(rt.Controller.RealMode);
        Assert.True(settings.ModeReel);

        rt.SuspendController(false);
        Assert.False(rt.Controller.Suspended);
        Assert.True(rt.Controller.RealMode);
        Assert.True(settings.ModeReel);
        rt.ShutdownController();
    }

    [Fact]
    public void SetDemo_ne_persiste_pas_simulation_dans_ModeReel()
    {
        var path = Path.Combine(_dir, "demo-settings.json");
        SettingsStore.SetDataDirectoryOverride(_dir);
        try
        {
            var settings = new ProximitySettings { ModeReel = true, JournalLevelUserChosen = true };
            SettingsStore.Save(settings, path);
            var ble = new FakeBle();
            using var j = new Journal(Path.Combine(_dir, "j2"));
            var rt = new ProximityRuntime(ble, j, settings, new PxkVerifier(null));
            rt.Controller.SetRealMode(true);
            rt.SetDemo(true);
            Assert.False(rt.Controller.RealMode);
            Assert.True(settings.ModeReel);
            rt.SetDemo(false);
            Assert.True(rt.Controller.RealMode);
            Assert.True(SettingsStore.Load(path).ModeReel);
            rt.ShutdownController();
        }
        finally
        {
            SettingsStore.SetDataDirectoryOverride(null);
        }
    }

    private sealed class FakeBle : IBleAdvertisementSource
    {
        public event Action<BleAdvertisement>? Advertisement
        {
            add { }
            remove { }
        }
        public event Action<bool, string>? StatusChanged
        {
            add { }
            remove { }
        }
        public long TotalReceived => 0;
        public long TotalPxkPayloads => 0;
        public void Start() { }
        public void Stop() { }
        public void Dispose() { }
    }
}
