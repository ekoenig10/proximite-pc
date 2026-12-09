using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

public class AdvertisementDeduperTests
{
    private static readonly byte[] KeyId = [0x11, 0x22, 0x33, 0x44];
    private static readonly byte[] KeyIdB = [0xAA, 0xBB, 0xCC, 0xDD];

    [Fact]
    public void Doublon_a_10_ms_ignore_annonce_a_100_ms_conservee()
    {
        var d = new AdvertisementDeduper();
        Assert.Equal(DedupOutcome.Unique, d.Consider(KeyId, 1000, 1.000));
        Assert.Equal(DedupOutcome.DuplicateIgnored, d.Consider(KeyId, 1000, 1.010)); // +10 ms
        Assert.Equal(DedupOutcome.Unique, d.Consider(KeyId, 1000, 1.100)); // +100 ms : emission suivante
        Assert.Equal(2, d.TotalUnique);
        Assert.Equal(1, d.TotalDuplicates);
        Assert.Equal(3, d.TotalSeen);
    }

    [Fact]
    public void Compteurs_differents_jamais_dedoublonnes()
    {
        var d = new AdvertisementDeduper();
        Assert.Equal(DedupOutcome.Unique, d.Consider(KeyId, 1000, 1.000));
        Assert.Equal(DedupOutcome.Unique, d.Consider(KeyId, 1001, 1.005));
        Assert.Equal(2, d.TotalUnique);
        Assert.Equal(0, d.TotalDuplicates);
    }

    [Fact]
    public void KeyId_differents_meme_compteur_distincts()
    {
        var d = new AdvertisementDeduper();
        Assert.Equal(DedupOutcome.Unique, d.Consider(KeyId, 1000, 1.000));
        Assert.Equal(DedupOutcome.Unique, d.Consider(KeyIdB, 1000, 1.005));
        Assert.Equal(2, d.TotalUnique);
    }

    [Fact]
    public void Rejeu_hostile_reste_affaire_du_verificateur_pas_du_deduper()
    {
        // Le deduper ne rejette pas un compteur plus ancien : PxkVerifier le fait.
        // Ici on verifie seulement qu'un meme (keyId, compteur) apres > 40 ms reste Unique.
        var d = new AdvertisementDeduper();
        Assert.Equal(DedupOutcome.Unique, d.Consider(KeyId, 5000, 10.0));
        Assert.Equal(DedupOutcome.Unique, d.Consider(KeyId, 5000, 10.050));
        Assert.Equal(DedupOutcome.DuplicateIgnored, d.Consider(KeyId, 5000, 10.070));
    }

    [Fact]
    public void Payload_extrait_keyId_et_compteur()
    {
        var key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
        var payload = PxkVerifier.BuildPayload(key, 4242);
        var d = new AdvertisementDeduper();
        Assert.Equal(DedupOutcome.Unique, d.ConsiderPayload(payload, 1.0));
        Assert.Equal(DedupOutcome.DuplicateIgnored, d.ConsiderPayload(payload, 1.02));
        Assert.True(AdvertisementDeduper.TryReadIdentity(payload, out var kid, out uint c));
        Assert.Equal(4242u, c);
        Assert.Equal(4, kid.Length);
    }

    [Fact]
    public void Gap_documente_est_40_ms()
    {
        Assert.Equal(40.0, AdvertisementDeduper.GapMs);
        Assert.Equal(2.0, AdvertisementDeduper.RetentionSec);
    }
}
