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
        Assert.Equal(-72, s.EntreeProche);
        Assert.Equal(-78, s.SortieProche);
        Assert.Equal(-88, s.Loin);
        Assert.Equal(4.5, s.ConfirmLoinSec);
        Assert.Equal(3, s.ConfirmTendanceSec);
        Assert.Equal(3, s.FenetreSec);
        Assert.Equal(8, s.PerduApresSec);
        Assert.Equal(-1.5, s.PenteTendance);
        Assert.Equal("", s.ApkUrl);
        Assert.True(s.AutoUpdate);
        Assert.Null(s.Validate());
    }

    [Fact]
    public void Reglages_aller_retour_et_validation()
    {
        var path = Path.Combine(_dir, "reglages.json");
        var apk = "https://github.com/acme/proximite-pc/releases/latest/download/ProximitePC.apk";
        var s = new ProximitySettings
        {
            EntreeProche = -65, SortieProche = -70, Loin = -80,
            ApkUrl = apk, GithubOwner = "acme",
        };
        SettingsStore.Save(s, path);
        var l = SettingsStore.Load(path);
        Assert.Equal(-65, l.EntreeProche);
        Assert.Equal(apk, l.ApkUrl);

        Assert.NotNull(new ProximitySettings { SortieProche = -60 }.Validate()); // sortie >= entree
        Assert.NotNull(new ProximitySettings { Loin = -70 }.Validate());           // loin >= sortie
        Assert.NotNull(new ProximitySettings { ConfirmTendanceSec = 10 }.Validate());

        File.WriteAllText(path, "{ pas du json");
        Assert.Equal(-72, SettingsStore.Load(path).EntreeProche);
        Assert.Equal(-72, SettingsStore.Load(Path.Combine(_dir, "absent.json")).EntreeProche);
    }

    [Fact]
    public void Load_migre_apkUrl_hors_github_vers_releases_ou_vide()
    {
        var path = Path.Combine(_dir, "reglages-mig.json");
        var s = new ProximitySettings
        {
            ApkUrl = "https://exemple.org/ancien.apk",
            GithubOwner = "acme",
        };
        SettingsStore.Save(s, path);
        var l = SettingsStore.Load(path);
        Assert.Equal(
            "https://github.com/acme/proximite-pc/releases/latest/download/ProximitePC.apk",
            l.ApkUrl);

        var path2 = Path.Combine(_dir, "reglages-mig-vide.json");
        SettingsStore.Save(new ProximitySettings { ApkUrl = "https://exemple.org/x.apk" }, path2);
        Assert.Equal("", SettingsStore.Load(path2).ApkUrl);
    }

    [Fact]
    public void Journal_ecrit_sans_planter()
    {
        using var j = new Journal(Path.Combine(_dir, "sous", "journaux"));
        j.Write("test 1");
        j.Write("test 2");
        j.Flush(TimeSpan.FromSeconds(2));
        var lines = File.ReadAllLines(j.FilePath);
        Assert.Equal(2, lines.Length);
        Assert.Contains("test 2", lines[1]);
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
    public void Calcule_des_seuils_coherents_2m_proche_5m_loin()
    {
        var samples = new Dictionary<CalibrationStep, List<double>>
        {
            [CalibrationStep.Colle] = Around(-55, 3, 60, 1),
            [CalibrationStep.DeuxMetres] = Around(-72, 4, 60, 2),
            [CalibrationStep.CinqMetres] = Around(-90, 4, 60, 3),
            [CalibrationStep.DixMetres] = Around(-98, 4, 60, 4),
        };
        var r = Calibrator.Compute(samples, new ProximitySettings());
        Assert.Null(r.Proposed.Validate());
        Assert.True(r.Proposed.EntreeProche <= -68, "2 m doit rester PROCHE");
        Assert.True(r.Proposed.Loin <= Calibrator.LoinPrudentMax);
        Assert.True(r.Proposed.SortieProche - r.Proposed.Loin >= 6);
        Assert.Equal(4, r.Steps.Count);
        Assert.True(r.Steps[(int)CalibrationStep.Colle].P50 > r.Steps[(int)CalibrationStep.DeuxMetres].P50);
    }

    [Fact]
    public void Mesures_insuffisantes_ne_changent_rien()
    {
        var samples = new Dictionary<CalibrationStep, List<double>>
        {
            [CalibrationStep.DeuxMetres] = new() { -70, -71 },
        };
        var r = Calibrator.Compute(samples, new ProximitySettings());
        Assert.Equal(new ProximitySettings().Loin, r.Proposed.Loin);
        Assert.NotEmpty(r.Warnings);
    }

    [Fact]
    public void Sanitize_ne_touche_pas_un_LOIN_serre_volontaire()
    {
        var s = new ProximitySettings { EntreeProche = -60, SortieProche = -66, Loin = -72, ConfirmLoinSec = 2 };
        Assert.False(s.SanitizeAggressiveThresholds());
        Assert.Equal(-72, s.Loin);
    }

    [Fact]
    public void Sanitize_corrige_hysteresis_nulle()
    {
        var s = new ProximitySettings { EntreeProche = -60, SortieProche = -62, Loin = -61 };
        Assert.True(s.SanitizeAggressiveThresholds());
        Assert.True(s.SortieProche - s.Loin >= 4);
        Assert.Null(s.Validate());
    }

    [Fact]
    public void Calibrage_propose_confirm_2s()
    {
        var samples = new Dictionary<CalibrationStep, List<double>>
        {
            [CalibrationStep.Colle] = Around(-45, 2, 30, 1),
            [CalibrationStep.DeuxMetres] = Around(-76, 3, 30, 2),
            [CalibrationStep.CinqMetres] = Around(-90, 3, 30, 3),
            [CalibrationStep.DixMetres] = Around(-95, 3, 30, 4),
        };
        var r = Calibrator.Compute(samples, new ProximitySettings());
        Assert.Equal(2, r.Proposed.ConfirmLoinSec);
        Assert.Equal(2, r.Proposed.ConfirmTendanceSec);
    }
}



