using System.Text.Json;
using System.Text.RegularExpressions;
using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

/// <summary>Verrouille la cible GitHub ekoenig10/proximite-pc (constantes + manifests).</summary>
public class GithubTargetTests
{
    private const string ExpectedOwner = "ekoenig10";
    private const string ExpectedRepo = "proximite-pc";
    private const string ExpectedApkUrl =
        "https://github.com/ekoenig10/proximite-pc/releases/latest/download/ProximitePC.apk";
    private const string ExpectedVersionJsonUrl =
        "https://github.com/ekoenig10/proximite-pc/releases/latest/download/version.json";

    private static string? TryFindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, ".git")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }

    private static string RequireRepoRoot()
    {
        var root = TryFindRepoRoot();
        Skip.If(root is null, "racine dépôt (.git) introuvable depuis le dossier de test");
        return root!;
    }

    [Fact]
    public void Constantes_github_figees()
    {
        Assert.Equal(ExpectedOwner, UpdateConfig.GITHUB_OWNER);
        Assert.Equal(ExpectedRepo, UpdateConfig.GITHUB_REPO);
    }

    [Fact]
    public void Urls_par_defaut_pointent_vers_ekoenig10_proximite_pc()
    {
        Assert.Equal(ExpectedApkUrl, UpdateConfig.DefaultApkUrl());
        Assert.Equal(ExpectedVersionJsonUrl, UpdateConfig.LatestDownloadUrl("version.json"));
        Assert.Equal(ExpectedApkUrl, UpdateConfig.DefaultApkUrl(new ProximitySettings()));
    }

    [SkippableFact]
    public void Version_json_racine_et_sortie_android_apkUrl_fige()
    {
        var root = RequireRepoRoot();
        var paths = new[]
        {
            Path.Combine(root, "version.json"),
            Path.Combine(root, "android", "sortie", "version.json"),
        };
        var forbidden = new[] { "REPO", "OWNER", "<compte>", "drive.google" };

        foreach (var path in paths)
        {
            Assert.True(File.Exists(path), $"fichier manquant : {path}");
            var text = File.ReadAllText(path);
            using var doc = JsonDocument.Parse(text);
            Assert.True(doc.RootElement.TryGetProperty("apkUrl", out var apkUrlProp),
                $"apkUrl absent dans {path}");
            Assert.Equal(ExpectedApkUrl, apkUrlProp.GetString());
            foreach (var token in forbidden)
                Assert.DoesNotContain(token, text, StringComparison.Ordinal);
        }
    }

    [SkippableFact]
    public void UpdateChecker_kt_constantes_figees()
    {
        var root = RequireRepoRoot();
        var path = Path.Combine(root, "android", "app", "src", "main", "java",
            "fr", "koenig", "proxkey", "UpdateChecker.kt");
        Assert.True(File.Exists(path), $"fichier manquant : {path}");
        var text = File.ReadAllText(path);

        Assert.Matches(new Regex(@"const\s+val\s+GITHUB_OWNER\s*=\s*""ekoenig10"""), text);
        Assert.Matches(new Regex(@"const\s+val\s+GITHUB_REPO\s*=\s*""proximite-pc"""), text);
    }
}
