using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

public class ApkVersionOnlyAcceptTests
{
    private static readonly byte[] Key = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();

    private static Func<byte[], int?> Parser(long center) => raw =>
        PxkApkVersion.TryParseNearCounter(raw, Key, center, out var code, out _) ? code : null;

    [Fact]
    public void Version_seule_adresse_connue_marque_ok()
    {
        long c = 1000;
        var raw = PxkApkVersion.BuildData(Key, c, 10600);
        var auth = new ApkVersionOnlyAccept.AuthMemory(0xABCD, 10.0, c);
        var r = ApkVersionOnlyAccept.TryAccept(
            true, null, raw, 0xABCD, 20.0, auth, Parser(c), out var code, out var detail);
        Assert.Equal(ApkVersionOnlyAccept.Result.Detected, r);
        Assert.Equal(10600, code);
        Assert.Equal("marque OK", detail);
    }

    [Fact]
    public void Version_seule_adresse_inconnue_ignoree()
    {
        var raw = PxkApkVersion.BuildData(Key, 1000, 10600);
        var r = ApkVersionOnlyAccept.TryAccept(
            true, null, raw, 0x1111, 20.0, null, Parser(1000), out _, out var detail);
        Assert.Equal(ApkVersionOnlyAccept.Result.IgnoredUnknownAddress, r);
        Assert.Equal("adresse inconnue", detail);
    }

    [Fact]
    public void Version_seule_marque_invalide_ignoree()
    {
        var raw = PxkApkVersion.BuildData(Key, 1000, 10600);
        raw[3] ^= 0xFF;
        var auth = new ApkVersionOnlyAccept.AuthMemory(0xABCD, 10.0, 1000);
        var r = ApkVersionOnlyAccept.TryAccept(
            true, null, raw, 0xABCD, 20.0, auth, Parser(1000), out _, out var detail);
        Assert.Equal(ApkVersionOnlyAccept.Result.IgnoredInvalidMark, r);
        Assert.Equal("marque invalide", detail);
    }

    [Fact]
    public void Compteur_plus_moins_1_accepte_plus_moins_2_refuse()
    {
        long c = 1000;
        var auth = new ApkVersionOnlyAccept.AuthMemory(1, 10.0, c);

        var okMinus = PxkApkVersion.BuildData(Key, c - 1, 10601);
        Assert.Equal(ApkVersionOnlyAccept.Result.Detected,
            ApkVersionOnlyAccept.TryAccept(true, null, okMinus, 1, 11.0, auth, Parser(c), out var codeM, out _));
        Assert.Equal(10601, codeM);

        var okPlus = PxkApkVersion.BuildData(Key, c + 1, 10601);
        Assert.Equal(ApkVersionOnlyAccept.Result.Detected,
            ApkVersionOnlyAccept.TryAccept(true, null, okPlus, 1, 11.0, auth, Parser(c), out _, out _));

        var bad = PxkApkVersion.BuildData(Key, c + 2, 10601);
        Assert.Equal(ApkVersionOnlyAccept.Result.IgnoredInvalidMark,
            ApkVersionOnlyAccept.TryAccept(true, null, bad, 1, 11.0, auth, Parser(c), out _, out _));
    }

    [Fact]
    public void Pas_scan_response_ou_avec_pxk_pas_applicable()
    {
        var raw = PxkApkVersion.BuildData(Key, 1000, 10600);
        var auth = new ApkVersionOnlyAccept.AuthMemory(1, 10.0, 1000);
        Assert.Equal(ApkVersionOnlyAccept.Result.NotVersionOnly,
            ApkVersionOnlyAccept.TryAccept(false, null, raw, 1, 11.0, auth, Parser(1000), out _, out _));
        Assert.Equal(ApkVersionOnlyAccept.Result.NotVersionOnly,
            ApkVersionOnlyAccept.TryAccept(true, new byte[19], raw, 1, 11.0, auth, Parser(1000), out _, out _));
    }

    [Fact]
    public void Auth_expiree_apres_60_s()
    {
        var raw = PxkApkVersion.BuildData(Key, 1000, 10600);
        var auth = new ApkVersionOnlyAccept.AuthMemory(1, 10.0, 1000);
        Assert.False(ApkVersionOnlyAccept.IsFresh(auth, 1, 10.0 + ApkVersionOnlyAccept.AuthAddressTtlSec + 0.1));
        Assert.Equal(ApkVersionOnlyAccept.Result.IgnoredUnknownAddress,
            ApkVersionOnlyAccept.TryAccept(
                true, null, raw, 1, 10.0 + ApkVersionOnlyAccept.AuthAddressTtlSec + 1, auth, Parser(1000), out _, out _));
    }
}
