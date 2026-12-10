using ProximitePC.Engine;
using Xunit;

namespace ProximitePC.Tests;

public class ApkVersionStatusTests
{
    [Fact]
    public void Non_detectee_sans_reseau_a_determiner_gris()
    {
        var v = ApkVersionStatus.Decide(new ApkVersionInputs(
            ApkInstalledKind.NonDetectee, null, null, null, LatestVerified: false));
        Assert.Equal(ApkUpdateDecision.ADeterminer, v.Decision);
        Assert.Equal(ApkStatusTone.Gris, v.Tone);
        Assert.Contains("non détectée (téléphone non vu)", v.Ligne);
        Assert.Contains("non vérifiée", v.Ligne);
        Assert.Contains("à déterminer", v.Ligne);
        Assert.DoesNotContain("Mise à jour : OUI", v.Ligne);
    }

    [Fact]
    public void Ancienne_avec_derniere_connue_oui_orange()
    {
        var v = ApkVersionStatus.Decide(new ApkVersionInputs(
            ApkInstalledKind.Ancienne, null, 10600, "1.6.0", LatestVerified: true));
        Assert.Equal(ApkUpdateDecision.MiseAJourOui, v.Decision);
        Assert.Equal(ApkStatusTone.Orange, v.Tone);
        Assert.Equal("Version installée : inconnue (ancienne version) — Mise à jour : OUI", v.Ligne);
    }

    [Fact]
    public void Detectee_inferieure_oui()
    {
        var v = ApkVersionStatus.Decide(new ApkVersionInputs(
            ApkInstalledKind.Detectee, 10400, 10600, "1.6.0", LatestVerified: true));
        Assert.Equal(ApkUpdateDecision.MiseAJourOui, v.Decision);
        Assert.Equal(
            "APK du téléphone : installée 1.4.0 (10400) — dernière disponible 1.6.0 (10600) → Mise à jour : OUI",
            v.Ligne);
    }

    [Fact]
    public void Detectee_a_jour_non_vert()
    {
        var v = ApkVersionStatus.Decide(new ApkVersionInputs(
            ApkInstalledKind.Detectee, 10600, 10600, "1.6.0", LatestVerified: true));
        Assert.Equal(ApkUpdateDecision.AJour, v.Decision);
        Assert.Equal(ApkStatusTone.Vert, v.Tone);
        Assert.Contains("Mise à jour : NON", v.Ligne);
    }

    [Fact]
    public void Detectee_sans_reseau_a_determiner()
    {
        var v = ApkVersionStatus.Decide(new ApkVersionInputs(
            ApkInstalledKind.Detectee, 10400, null, null, LatestVerified: false));
        Assert.Equal(ApkUpdateDecision.ADeterminer, v.Decision);
        Assert.Equal(ApkStatusTone.Gris, v.Tone);
        Assert.Contains("non vérifiée", v.Ligne);
        Assert.DoesNotContain("Mise à jour : OUI", v.Ligne);
    }

    [Fact]
    public void Ancienne_sans_reseau_dit_oui()
    {
        var v = ApkVersionStatus.Decide(new ApkVersionInputs(
            ApkInstalledKind.Ancienne, null, null, null, LatestVerified: false));
        Assert.Equal(ApkUpdateDecision.MiseAJourOui, v.Decision);
        Assert.Equal("Version installée : inconnue (ancienne version) — Mise à jour : OUI", v.Ligne);
    }
}
