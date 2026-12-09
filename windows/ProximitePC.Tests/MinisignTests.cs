using System.Security;
using System.Text;
using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

public class MinisignTests
{
    [Fact]
    public void Sign_and_verify_roundtrip_with_trusted_comment()
    {
        var (seed, keyId, pk) = Minisign.GenerateKeyPair();
        var pubB64 = Convert.ToBase64String(
            new byte[] { (byte)'E', (byte)'d' }
                .Concat(keyId)
                .Concat(pk)
                .ToArray());

        var data = Encoding.UTF8.GetBytes("contenu de test ProximitePC");
        var sig = Minisign.SignBytes(data, seed, keyId, "ProximitePC.exe", "1.3.0");
        Minisign.VerifyBytes(data, sig, pubB64, "ProximitePC.exe", "1.3.0");
    }

    [Fact]
    public void Refuse_wrong_version_in_trusted_comment()
    {
        var (seed, keyId, pk) = Minisign.GenerateKeyPair();
        var pubB64 = Convert.ToBase64String(
            new byte[] { (byte)'E', (byte)'d' }.Concat(keyId).Concat(pk).ToArray());
        var data = Encoding.UTF8.GetBytes("payload");
        var sig = Minisign.SignBytes(data, seed, keyId, "ProximitePC.exe", "1.3.0");
        Assert.Throws<SecurityException>(() =>
            Minisign.VerifyBytes(data, sig, pubB64, "ProximitePC.exe", "1.2.0"));
    }

    [Fact]
    public void Refuse_tampered_payload()
    {
        var (seed, keyId, pk) = Minisign.GenerateKeyPair();
        var pubB64 = Convert.ToBase64String(
            new byte[] { (byte)'E', (byte)'d' }.Concat(keyId).Concat(pk).ToArray());
        var data = Encoding.UTF8.GetBytes("payload");
        var sig = Minisign.SignBytes(data, seed, keyId, "version.json", "1.3.0");
        var tampered = Encoding.UTF8.GetBytes("payload!");
        Assert.Throws<SecurityException>(() =>
            Minisign.VerifyBytes(tampered, sig, pubB64, "version.json", "1.3.0"));
    }

    [Fact]
    public void Production_public_key_parses()
    {
        Assert.True(Minisign.TryParsePublicKey(UpdateTrust.MinisignPublicKeyBase64, out var keyId, out var pk));
        Assert.Equal(8, keyId.Length);
        Assert.Equal(32, pk.Length);
    }
}
