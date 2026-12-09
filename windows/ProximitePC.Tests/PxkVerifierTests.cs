using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

public class PxkVerifierTests
{
    private static readonly byte[] Key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();

    private static DateTimeOffset At(long counter, int secondsIntoWindow = 5) =>
        DateTimeOffset.FromUnixTimeSeconds(counter * PxkVerifier.WindowSeconds + secondsIntoWindow);

    [Fact]
    public void Payload_est_compatible_avec_l_implementation_Python_de_reference()
    {
        // genere avec proximite_core.py : cle = bytes(range(32)), compteur = 1000
        const string attendu = "01630dcd29000003e8e27bb8df625fd493609c";
        var payload = PxkVerifier.BuildPayload(Key, 1000);
        Assert.Equal(attendu, Convert.ToHexString(payload).ToLowerInvariant());
        Assert.Equal(PxkVerifier.PayloadLength, payload.Length);
        Assert.Equal(PxkStatus.Ok, new PxkVerifier(Key).Verify(Convert.FromHexString(attendu), At(1000)));
    }

    [Fact]
    public void Annonce_valide_acceptee()
    {
        var v = new PxkVerifier(Key);
        Assert.Equal(PxkStatus.Ok, v.Verify(PxkVerifier.BuildPayload(Key, 5000), At(5000)));
        Assert.Equal(0, v.Rejects);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public void Fenetres_moins1_0_plus1_acceptees(int offset)
    {
        var v = new PxkVerifier(Key);
        Assert.Equal(PxkStatus.Ok, v.Verify(PxkVerifier.BuildPayload(Key, 5000 + offset), At(5000)));
    }

    [Theory]
    [InlineData(-2)]
    [InlineData(2)]
    [InlineData(100)]
    public void Hors_fenetre_rejete(int offset)
    {
        var v = new PxkVerifier(Key);
        Assert.Equal(PxkStatus.HorsFenetre, v.Verify(PxkVerifier.BuildPayload(Key, 5000 + offset), At(5000)));
        Assert.Equal(1, v.Rejects);
        Assert.Equal("hors_fenetre", v.LastRejectReason);
    }

    [Fact]
    public void Rejeu_d_un_compteur_plus_ancien_rejete_mais_meme_compteur_accepte()
    {
        var v = new PxkVerifier(Key);
        Assert.Equal(PxkStatus.Ok, v.Verify(PxkVerifier.BuildPayload(Key, 5001), At(5000)));
        // meme compteur : le telephone annonce plusieurs fois par fenetre
        Assert.Equal(PxkStatus.Ok, v.Verify(PxkVerifier.BuildPayload(Key, 5001), At(5000, 20)));
        // compteur plus ancien que le maximum accepte => rejeu
        Assert.Equal(PxkStatus.Rejeu, v.Verify(PxkVerifier.BuildPayload(Key, 5000), At(5000)));
        Assert.Equal(PxkStatus.Rejeu, v.Verify(PxkVerifier.BuildPayload(Key, 4999), At(5000)));
    }

    [Fact]
    public void Tag_falsifie_rejete()
    {
        var v = new PxkVerifier(Key);
        var p = PxkVerifier.BuildPayload(Key, 5000);
        p[^1] ^= 0x01;
        Assert.Equal(PxkStatus.HmacInvalide, v.Verify(p, At(5000)));
    }

    [Fact]
    public void Compteur_modifie_invalide_le_tag()
    {
        var v = new PxkVerifier(Key);
        var p = PxkVerifier.BuildPayload(Key, 5000);
        p[8] ^= 0x01; // compteur 5001 : dans la fenetre mais tag calcule pour 5000
        Assert.Equal(PxkStatus.HmacInvalide, v.Verify(p, At(5000)));
    }

    [Fact]
    public void Tag_invalide_ne_consomme_pas_le_compteur()
    {
        var v = new PxkVerifier(Key);
        var faux = PxkVerifier.BuildPayload(Key, 5001);
        faux[^1] ^= 0xFF;
        Assert.Equal(PxkStatus.HmacInvalide, v.Verify(faux, At(5000)));
        // une vraie annonce de la fenetre 5000 reste acceptee (le faux n'a pas avance le maximum)
        Assert.Equal(PxkStatus.Ok, v.Verify(PxkVerifier.BuildPayload(Key, 5000), At(5000)));
    }

    [Fact]
    public void Autre_cle_format_et_absence_de_cle()
    {
        var autre = Enumerable.Range(100, 32).Select(i => (byte)i).ToArray();
        var v = new PxkVerifier(Key);
        Assert.Equal(PxkStatus.AutreCle, v.Verify(PxkVerifier.BuildPayload(autre, 5000), At(5000)));
        Assert.Equal(PxkStatus.Format, v.Verify(new byte[18], At(5000)));
        var mauvaiseVersion = PxkVerifier.BuildPayload(Key, 5000);
        mauvaiseVersion[0] = 2;
        Assert.Equal(PxkStatus.Format, v.Verify(mauvaiseVersion, At(5000)));
        Assert.Equal(PxkStatus.PasDeCle, new PxkVerifier(null).Verify(PxkVerifier.BuildPayload(Key, 5000), At(5000)));
        Assert.False(new PxkVerifier(null).HasKey);
    }

    [Fact]
    public void Cle_de_mauvaise_taille_refusee()
    {
        Assert.Throws<ArgumentException>(() => new PxkVerifier(new byte[16]));
    }
}
