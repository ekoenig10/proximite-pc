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
                null));
    }

    [Fact]
    public void Version_plus_recente_uniquement()
    {
        Assert.True(UpdateChecker.TryVersion("v1.2.1", out var a));
        Assert.True(UpdateChecker.TryVersion("1.2.0", out var b));
        Assert.True(a > b);
    }
}
