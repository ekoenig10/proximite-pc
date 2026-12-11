using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

/// <summary>1.6.6 : ModeReel ignoré à la lecture, jamais réécrit ; toujours réel.</summary>
public class ModeReelPersistenceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ProximitePC-modereel-" + Guid.NewGuid().ToString("N"));

    public ModeReelPersistenceTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* ignore */ }
    }

    [Fact]
    public void ModeReel_json_ignore_reste_true_en_memoire()
    {
        Assert.True(new ProximitySettings().ModeReel);
    }

    [Fact]
    public void Ancien_json_avec_ModeReel_false_est_ignore_a_la_lecture()
    {
        var path = Path.Combine(_dir, "reglages.json");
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
              "Theme": "Dark",
              "JournalLevel": "Detailed",
              "JournalLevelUserChosen": true,
              "ModeReel": false
            }
            """);
        var s = SettingsStore.Load(path);
        // JsonIgnore : la valeur JSON n'est pas appliquée → défaut true.
        Assert.True(s.ModeReel);
    }

    [Fact]
    public void Save_n_ecrit_plus_ModeReel()
    {
        var path = Path.Combine(_dir, "out.json");
        var s = new ProximitySettings { JournalLevelUserChosen = true, ModeReel = false };
        SettingsStore.Save(s, path);
        var text = File.ReadAllText(path);
        Assert.DoesNotContain("ModeReel", text, StringComparison.OrdinalIgnoreCase);
    }
}
