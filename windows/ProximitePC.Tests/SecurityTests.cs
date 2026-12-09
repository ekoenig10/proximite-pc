using System.Security;
using System.Security.Cryptography;
using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

public class SecurityTests
{
    private static readonly byte[] Key = Enumerable.Range(0, 32).Select(i => (byte)(255 - i)).ToArray();

    [Fact]
    public void Comparaison_tag_utilise_FixedTimeEquals_comportement()
    {
        // Deux tags valides pour des compteurs différents ne doivent pas passer
        // pour le mauvais compteur ; le chemin Ok reste stable.
        var v = new PxkVerifier(Key);
        var now = DateTimeOffset.FromUnixTimeSeconds(9000L * 30 + 5);
        Assert.Equal(PxkStatus.Ok, v.Verify(PxkVerifier.BuildPayload(Key, 9000), now));
        var forged = PxkVerifier.BuildPayload(Key, 9000);
        forged[9] ^= 0xff;
        Assert.Equal(PxkStatus.HmacInvalide, v.Verify(forged, now));
    }

    [Fact]
    public void Cle_generee_par_CSPRNG_longueur_32()
    {
        var a = DpapiKeyStore.GenerateKey();
        var b = DpapiKeyStore.GenerateKey();
        Assert.Equal(32, a.Length);
        Assert.Equal(32, b.Length);
        Assert.False(a.SequenceEqual(b));
    }

    [Fact]
    public async Task Download_refuse_non_https()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await UpdateChecker.DownloadAndVerifyAsync(
                "http://example.com/x.exe",
                Path.Combine(Path.GetTempPath(), "pxk-test.exe"),
                null,
                "https://github.com/acme/x.exe.minisig",
                "ProximitePC.exe",
                "1.0.0"));
    }

    [Fact]
    public async Task Download_refuse_hote_non_github()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await UpdateChecker.DownloadAndVerifyAsync(
                "https://example.com/x.exe",
                Path.Combine(Path.GetTempPath(), "pxk-test.exe"),
                null,
                "https://github.com/acme/x.exe.minisig",
                "ProximitePC.exe",
                "1.0.0"));
    }

    [Fact]
    public async Task Download_refuse_sans_minisig()
    {
        await Assert.ThrowsAsync<SecurityException>(async () =>
            await UpdateChecker.DownloadAndVerifyAsync(
                "https://github.com/acme/proximite-pc/releases/download/v1.0.0/ProximitePC.exe",
                Path.Combine(Path.GetTempPath(), "pxk-test.exe"),
                null,
                "",
                "ProximitePC.exe",
                "1.0.0"));
    }

    [Fact]
    public void Hotes_maj_limites_a_github()
    {
        Assert.True(UpdateConfig.IsAllowedUpdateUrl(
            "https://github.com/acme/proximite-pc/releases/latest/download/ProximitePC.apk"));
        Assert.True(UpdateConfig.IsAllowedUpdateUrl(
            "https://objects.githubusercontent.com/github-production-release-asset-2e65be/1/x"));
        Assert.True(UpdateConfig.IsAllowedUpdateUrl(
            "https://release-assets.githubusercontent.com/github-production-release-asset/1/x"));
        Assert.True(UpdateConfig.IsAllowedUpdateUrl(
            "https://api.github.com/repos/acme/proximite-pc/releases/latest"));
        Assert.False(UpdateConfig.IsAllowedUpdateUrl("https://example.com/a.apk"));
        Assert.False(UpdateConfig.IsAllowedUpdateUrl("http://github.com/a/b/releases/latest/download/x.apk"));
        Assert.True(UpdateConfig.NeedsApkUrlMigration("https://exemple.org/ancien.apk"));
        Assert.False(UpdateConfig.NeedsApkUrlMigration(
            "https://github.com/acme/proximite-pc/releases/latest/download/ProximitePC.apk"));
    }

    [Fact]
    public void Apk_par_defaut_derive_du_compte_github()
    {
        // Owner embarqué non vide → URL GitHub Releases ; surcharge utilisateur prioritaire.
        var defaut = UpdateConfig.DefaultApkUrl();
        Assert.Contains("github.com/", defaut, StringComparison.Ordinal);
        Assert.EndsWith("/ProximitePC.apk", defaut, StringComparison.Ordinal);
        var s = new ProximitySettings { GithubOwner = "acme" };
        Assert.Equal(
            "https://github.com/acme/proximite-pc/releases/latest/download/ProximitePC.apk",
            UpdateConfig.DefaultApkUrl(s));
    }

    [Fact]
    public void Version_plus_recente_uniquement()
    {
        Assert.True(UpdateChecker.TryVersion("v1.2.1", out var a));
        Assert.True(UpdateChecker.TryVersion("1.2.0", out var b));
        Assert.True(a > b);
    }
}
