using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

public class PxkApkVersionTests
{
    private static readonly byte[] Key = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();

    [Fact]
    public void Build_et_parse_rond_trip()
    {
        var data = PxkApkVersion.BuildData(Key, 1000, 10600);
        Assert.Equal(4, data.Length);
        Assert.True(PxkApkVersion.TryParse(data, Key, 1000, out var code));
        Assert.Equal(10600, code);
        Assert.Equal("1.6.0", PxkApkVersion.NameFromCode(code));
    }

    [Fact]
    public void Marque_invalide_refusee()
    {
        var data = PxkApkVersion.BuildData(Key, 1000, 10600);
        data[3] ^= 0xFF;
        Assert.False(PxkApkVersion.TryParse(data, Key, 1000, out _));
    }

    [Fact]
    public void Extract_ancien_format_une_section_19()
    {
        var pxk = PxkVerifier.BuildPayload(Key, 1000);
        PxkApkVersion.ExtractSections(new[] { pxk }, out var p, out var v);
        Assert.Equal(19, p!.Length);
        Assert.Null(v);
    }

    [Fact]
    public void Extract_nouveau_format_deux_sections()
    {
        var pxk = PxkVerifier.BuildPayload(Key, 1000);
        var ver = PxkApkVersion.BuildData(Key, 1000, 10600);
        PxkApkVersion.ExtractSections(new[] { pxk, ver }, out var p, out var v);
        Assert.Equal(19, p!.Length);
        Assert.Equal(4, v!.Length);
        Assert.True(PxkApkVersion.TryParse(v, Key, 1000, out var code));
        Assert.Equal(10600, code);
    }

    [Fact]
    public void Extract_sections_concatenees_23_octets()
    {
        var pxk = PxkVerifier.BuildPayload(Key, 1000);
        var ver = PxkApkVersion.BuildData(Key, 1000, 10400);
        var concat = pxk.Concat(ver).ToArray();
        PxkApkVersion.ExtractSections(new[] { concat }, out var p, out var v);
        Assert.Equal(19, p!.Length);
        Assert.Equal(4, v!.Length);
    }

    [Fact]
    public void Verifier_lit_version_apres_auth()
    {
        var v = new PxkVerifier(Key);
        var payload = PxkVerifier.BuildPayload(Key, PxkVerifier.CurrentCounter(DateTimeOffset.UtcNow));
        Assert.Equal(PxkStatus.Ok, v.Verify(payload));
        var raw = PxkApkVersion.BuildData(Key, v.LastCounter, 10600);
        Assert.True(v.TryReadApkVersionCode(raw, v.LastCounter, out var code));
        Assert.Equal(10600, code);
    }
}
