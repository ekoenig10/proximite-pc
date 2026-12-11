using ProximitePC.Services.Deverrouillage;
using ProximitePC.ViewModels;
using Xunit;

namespace ProximitePC.Tests;

public class DeverrouillageActivationFlowTests
{
    [Fact]
    public void Non_configure_affiche_bouton_principal()
    {
        var v = DeverrouillageActivationFlow.FromStatus(DeverrouillageStatusKind.ModuleNonInstalle);
        Assert.Equal(DeverrouillageActivationStep.NeedsSetup, v.Step);
        Assert.True(v.ShowPrimaryButton);
        Assert.Equal(DeverrouillageActivationFlow.PrimaryActivate, v.PrimaryButtonText);
        Assert.False(v.ShowPasswordPanel);
        Assert.False(v.ShowSecurityBanner);
        Assert.DoesNotContain("module", v.ResumeText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("UAC", v.ResumeText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Mise_a_jour_securite_bandeau_et_meme_bouton()
    {
        var v = DeverrouillageActivationFlow.FromStatus(DeverrouillageStatusKind.ModuleMiseAJourDisponible);
        Assert.True(v.ShowSecurityBanner);
        Assert.Equal(DeverrouillageActivationFlow.SecurityBanner, v.SecurityBannerText);
        Assert.True(v.ShowPrimaryButton);
        Assert.Equal(DeverrouillageActivationFlow.PrimaryActivate, v.PrimaryButtonText);
        Assert.True(DeverrouillageActivationFlow.PrimaryClickStartsElevation(v.Step == DeverrouillageActivationStep.NeedsSetup
            ? DeverrouillageStatusKind.ModuleMiseAJourDisponible
            : DeverrouillageStatusKind.ModuleNonInstalle));
    }

    [Fact]
    public void Apres_elevation_sans_mdp_vers_saisie()
    {
        Assert.Equal(
            DeverrouillageActivationStep.NeedsPassword,
            DeverrouillageActivationFlow.AfterElevatedExit(0, passwordAlreadySealed: false, wasSecurityUpdate: false));
    }

    [Fact]
    public void Apres_elevation_avec_mdp_conserve_vers_pret()
    {
        Assert.Equal(
            DeverrouillageActivationStep.Ready,
            DeverrouillageActivationFlow.AfterElevatedExit(0, passwordAlreadySealed: true, wasSecurityUpdate: true));
    }

    [Fact]
    public void Elevation_echouee_reste_setup()
    {
        Assert.Equal(
            DeverrouillageActivationStep.NeedsSetup,
            DeverrouillageActivationFlow.AfterElevatedExit(1, passwordAlreadySealed: false, wasSecurityUpdate: false));
    }

    [Fact]
    public void Preparing_masque_bouton_et_affiche_indicateur()
    {
        var v = DeverrouillageActivationFlow.FromStatus(
            DeverrouillageStatusKind.ModuleNonInstalle, preparing: true);
        Assert.Equal(DeverrouillageActivationStep.Preparing, v.Step);
        Assert.False(v.ShowPrimaryButton);
        Assert.True(v.Preparing);
        Assert.Equal(DeverrouillageActivationFlow.PreparingText, v.ResumeText);
    }

    [Fact]
    public void Pret_affiche_message_final()
    {
        var v = DeverrouillageActivationFlow.FromStatus(DeverrouillageStatusKind.ActifEtPret);
        Assert.Equal(DeverrouillageActivationStep.Ready, v.Step);
        Assert.Equal(DeverrouillageActivationFlow.ReadyMessage, v.StatusLine);
        Assert.True(v.ShowAdvanced);
        Assert.DoesNotContain("TPM", v.StatusLine!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("pipe", v.StatusLine!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Libelles_sans_jargon()
    {
        foreach (var s in new[]
                 {
                     DeverrouillageActivationFlow.PrimaryActivate,
                     DeverrouillageActivationFlow.SecurityBanner,
                     DeverrouillageActivationFlow.PasswordHint,
                     DeverrouillageActivationFlow.ConsentText,
                     DeverrouillageActivationFlow.ReadyMessage,
                     DeverrouillageActivationFlow.AdvancedHeader,
                     DeverrouillageActivationFlow.UninstallLabel,
                 })
        {
            Assert.DoesNotContain("module", s, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("UAC", s, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("TPM", s, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("pipe", s, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("credential", s, StringComparison.OrdinalIgnoreCase);
        }
    }
}
