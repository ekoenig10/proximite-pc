using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

public class StorageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "proximitepc-tests-" + Guid.NewGuid().ToString("N"));

    public StorageTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* temp */ }
    }

    [Fact]
    public void Dpapi_aller_retour_et_fichier_non_lisible_en_clair()
    {
        var path = Path.Combine(_dir, "cle.dpapi");
        var key = DpapiKeyStore.GenerateKey();
        Assert.Equal(32, key.Length);
        DpapiKeyStore.Save(key, path);
        Assert.True(DpapiKeyStore.Exists(path));

        var loaded = DpapiKeyStore.Load(path);
        Assert.Equal(key, loaded);
        var raw = File.ReadAllBytes(path);
        Assert.False(raw.AsSpan().IndexOf(key.AsSpan()) >= 0, "la cle ne doit pas apparaitre en clair");
    }

    [Fact]
    public void Dpapi_fichier_absent_ou_corrompu_donne_null()
    {
        Assert.Null(DpapiKeyStore.Load(Path.Combine(_dir, "absent.dpapi")));
        var bad = Path.Combine(_dir, "bad.dpapi");
        File.WriteAllBytes(bad, new byte[] { 1, 2, 3, 4 });
        Assert.Null(DpapiKeyStore.Load(bad));
    }

    [Fact]
    public void Texte_de_qr_et_hex()
    {
        var key = Enumerable.Range(0, 32).Select(i => (byte)(i * 8)).ToArray();
        var text = DpapiKeyStore.ToPairingText(key);
        Assert.StartsWith("PXK1:", text);
        Assert.DoesNotContain("=", text);
        Assert.DoesNotContain("+", text);
        Assert.DoesNotContain("/", text);
        Assert.Equal(64, DpapiKeyStore.ToHex(key).Length);
        // decodage base64url sans padding (comme l'APK)
        var b64 = text[5..].Replace('-', '+').Replace('_', '/');
        b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
        Assert.Equal(key, Convert.FromBase64String(b64));
    }

    [Fact]
    public void Reglages_par_defaut_conformes_au_cahier_des_charges()
    {
        var s = new ProximitySettings();
        Assert.Equal(-66, s.EntreeProche);
        Assert.Equal(-70, s.SortieProche);
        Assert.Equal(-80, s.Loin);
        Assert.Equal(5, s.ConfirmLoinSec);
        Assert.Equal(3, s.ConfirmTendanceSec);
        Assert.Equal(8, s.FenetreSec);
        Assert.Equal(8, s.PerduApresSec);
        Assert.Equal(-1.5, s.PenteTendance);
        Assert.Null(s.Validate());
    }

    [Fact]
    public void Reglages_aller_retour_et_validation()
    {
        var path = Path.Combine(_dir, "reglages.json");
        var s = new ProximitySettings { EntreeProche = -65, SortieProche = -70, Loin = -80, ApkUrl = "https://exemple.org/a.apk" };
        SettingsStore.Save(s, path);
        var l = SettingsStore.Load(path);
        Assert.Equal(-65, l.EntreeProche);
        Assert.Equal("https://exemple.org/a.apk", l.ApkUrl);

        Assert.NotNull(new ProximitySettings { SortieProche = -60 }.Validate()); // sortie >= entree
        Assert.NotNull(new ProximitySettings { Loin = -70 }.Validate());           // loin >= sortie
        Assert.NotNull(new ProximitySettings { ConfirmTendanceSec = 10 }.Validate());

        File.WriteAllText(path, "{ pas du json");
        Assert.Equal(-66, SettingsStore.Load(path).EntreeProche);
        Assert.Equal(-66, SettingsStore.Load(Path.Combine(_dir, "absent.json")).EntreeProche);
    }

    [Fact]
    public void Journal_ecrit_sans_planter()
    {
        var j = new Journal(Path.Combine(_dir, "sous", "journal.log"));
        j.Write("test 1");
        j.Write("test 2");
        var lines = File.ReadAllLines(j.FilePath);
        Assert.Equal(2, lines.Length);
        Assert.EndsWith("test 2", lines[1]);
    }
}

public class CalibratorTests
{
    private static List<double> Around(double center, double spread, int n, int seed)
    {
        var r = new Random(seed);
        return Enumerable.Range(0, n).Select(_ => Math.Round(center + (r.NextDouble() - 0.5) * 2 * spread)).ToList();
    }

    [Fact]
    public void Calcule_des_seuils_coherents()
    {
        var samples = new Dictionary<CalibrationStep, List<double>>
        {
            [CalibrationStep.Colle] = Around(-45, 3, 60, 1),
            [CalibrationStep.Assis] = Around(-62, 5, 60, 2),
            [CalibrationStep.UnMetre] = Around(-78, 4, 60, 3),
            [CalibrationStep.DeuxMetres] = Around(-88, 4, 60, 4),
        };
        var r = Calibrator.Compute(samples, new ProximitySettings());
        Assert.Null(r.Proposed.Validate());
        Assert.InRange(r.Proposed.EntreeProche, -70, -58);
        Assert.True(r.Proposed.Loin < r.Proposed.SortieProche);
        Assert.True(r.Proposed.Loin > -85);
        Assert.Equal(4, r.Steps.Count);
        Assert.True(r.Steps[(int)CalibrationStep.Colle].P50 > r.Steps[(int)CalibrationStep.Assis].P50);
    }

    [Fact]
    public void Mesures_insuffisantes_ne_changent_rien()
    {
        var samples = new Dictionary<CalibrationStep, List<double>>
        {
            [CalibrationStep.Assis] = new() { -60, -61 },
        };
        var r = Calibrator.Compute(samples, new ProximitySettings());
        Assert.Equal(new ProximitySettings().Loin, r.Proposed.Loin);
        Assert.NotEmpty(r.Warnings);
    }
}

