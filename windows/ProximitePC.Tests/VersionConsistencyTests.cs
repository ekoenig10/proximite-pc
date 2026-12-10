using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace ProximitePC.Tests;

/// <summary>
/// APK et version.json restent alignés ; l'exe peut être en avance (ex. 1.5.0 exe / 1.4.0 APK).
/// </summary>
public class VersionConsistencyTests
{
    private static string RepoRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null)
            {
                if (File.Exists(Path.Combine(dir.FullName, "version.json")) &&
                    Directory.Exists(Path.Combine(dir.FullName, "windows")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new InvalidOperationException("racine du dépôt introuvable");
        }
    }

    [Fact]
    public void Apk_et_version_json_alignes_exe_renseigne()
    {
        var root = RepoRoot;
        var csproj = File.ReadAllText(Path.Combine(root, "windows", "ProximitePC", "ProximitePC.csproj"));
        var gradle = File.ReadAllText(Path.Combine(root, "android", "app", "build.gradle.kts"));
        var jsonPath = Path.Combine(root, "version.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));

        var exeVer = Regex.Match(csproj, @"<Version>([^<]+)</Version>").Groups[1].Value;
        var apkName = Regex.Match(gradle, @"versionName\s*=\s*""([^""]+)""").Groups[1].Value;
        var apkCode = int.Parse(Regex.Match(gradle, @"versionCode\s*=\s*(\d+)").Groups[1].Value);
        var jsonName = doc.RootElement.GetProperty("versionName").GetString();
        var jsonCode = doc.RootElement.GetProperty("versionCode").GetInt32();
        var exeSha = doc.RootElement.GetProperty("exeSha256").GetString();

        Assert.False(string.IsNullOrWhiteSpace(exeVer));
        Assert.Equal(apkName, jsonName);
        Assert.Equal(apkCode, jsonCode);

        var apkParts = apkName.Split('.');
        Assert.True(apkParts.Length >= 3);
        var expectedApkCode = int.Parse(apkParts[0]) * 10000 + int.Parse(apkParts[1]) * 100 + int.Parse(apkParts[2]);
        Assert.Equal(expectedApkCode, apkCode);

        Assert.False(string.IsNullOrWhiteSpace(exeSha));
        Assert.Equal(64, exeSha!.Trim().Length);

        // Exe ≥ APK en versionnement sémantique (autorise exe en avance).
        Assert.True(Version.TryParse(exeVer, out var exeV));
        Assert.True(Version.TryParse(apkName, out var apkV));
        Assert.True(exeV >= apkV);
    }
}
