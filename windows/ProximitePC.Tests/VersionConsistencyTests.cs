using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace ProximitePC.Tests;

/// <summary>Une seule numérotation exe / APK / version.json (dérivée du tag à la release).</summary>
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
    public void Exe_apk_version_json_alignes()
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

        Assert.False(string.IsNullOrWhiteSpace(exeVer));
        Assert.Equal(exeVer, apkName);
        Assert.Equal(exeVer, jsonName);
        Assert.Equal(apkCode, jsonCode);

        var parts = exeVer.Split('.');
        Assert.True(parts.Length >= 3);
        var expectedCode = int.Parse(parts[0]) * 10000 + int.Parse(parts[1]) * 100 + int.Parse(parts[2]);
        Assert.Equal(expectedCode, apkCode);
    }
}
