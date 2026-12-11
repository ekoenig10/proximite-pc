using ProximitePC.Services.Deverrouillage;

namespace ProximitePC.ViewModels;

/// <summary>Étape visible du parcours d'activation (machine à états pure).</summary>
public enum DeverrouillageActivationStep
{
    /// <summary>Pas encore prêt : bouton principal pour configurer (évent. mise à jour sécurité).</summary>
    NeedsSetup,
    /// <summary>Attente du processus élevé (indicateur « Préparation… »).</summary>
    Preparing,
    /// <summary>Saisie mot de passe + consentement dans l'UI.</summary>
    NeedsPassword,
    /// <summary>Configuré : message final / interrupteur.</summary>
    Ready,
}

/// <summary>Décision d'affichage du parcours 1 clic (testable sans UI).</summary>
public readonly record struct DeverrouillageActivationView(
    DeverrouillageActivationStep Step,
    string ResumeText,
    bool ShowSecurityBanner,
    string? SecurityBannerText,
    bool ShowPrimaryButton,
    string PrimaryButtonText,
    bool ShowPasswordPanel,
    string PasswordHint,
    string ConsentText,
    bool ShowAdvanced,
    string? StatusLine,
    bool Preparing);

/// <summary>Machine à états pure : activation du déverrouillage automatique.</summary>
public static class DeverrouillageActivationFlow
{
    public const string PrimaryActivate = "Activer le déverrouillage automatique";
    public const string SecurityBanner = "Une mise à jour de sécurité est nécessaire";
    public const string PreparingText = "Préparation…";
    public const string PasswordHint =
        "Votre mot de passe Windows, gardé chiffré sur ce PC";
    public const string ConsentText =
        "J'autorise Proximité PC à enregistrer mon mot de passe Windows pour le déverrouillage automatique";
    public const string ReadyMessage =
        "Prêt : verrouillez (Win+L) puis approchez votre téléphone";
    public const string AdvancedHeader = "Options avancées";
    public const string UninstallLabel = "Désactiver et retirer";

    public static DeverrouillageActivationView FromStatus(
        DeverrouillageStatusKind kind,
        bool preparing = false,
        string? actionMessage = null)
    {
        if (preparing)
        {
            return new DeverrouillageActivationView(
                Step: DeverrouillageActivationStep.Preparing,
                ResumeText: PreparingText,
                ShowSecurityBanner: kind == DeverrouillageStatusKind.ModuleMiseAJourDisponible,
                SecurityBannerText: kind == DeverrouillageStatusKind.ModuleMiseAJourDisponible
                    ? SecurityBanner : null,
                ShowPrimaryButton: false,
                PrimaryButtonText: PrimaryActivate,
                ShowPasswordPanel: false,
                PasswordHint: PasswordHint,
                ConsentText: ConsentText,
                ShowAdvanced: false,
                StatusLine: actionMessage ?? PreparingText,
                Preparing: true);
        }

        return kind switch
        {
            DeverrouillageStatusKind.ModuleNonInstalle => new(
                DeverrouillageActivationStep.NeedsSetup,
                ResumeText: UiVisibleCopy.StatusNotConfigured,
                ShowSecurityBanner: false,
                SecurityBannerText: null,
                ShowPrimaryButton: true,
                PrimaryButtonText: PrimaryActivate,
                ShowPasswordPanel: false,
                PasswordHint: PasswordHint,
                ConsentText: ConsentText,
                ShowAdvanced: false,
                StatusLine: actionMessage,
                Preparing: false),

            DeverrouillageStatusKind.ModuleMiseAJourDisponible => new(
                DeverrouillageActivationStep.NeedsSetup,
                ResumeText: SecurityBanner,
                ShowSecurityBanner: true,
                SecurityBannerText: SecurityBanner,
                ShowPrimaryButton: true,
                PrimaryButtonText: PrimaryActivate,
                ShowPasswordPanel: false,
                PasswordHint: PasswordHint,
                ConsentText: ConsentText,
                ShowAdvanced: true,
                StatusLine: actionMessage,
                Preparing: false),

            DeverrouillageStatusKind.MotDePasseAEnregistrer => new(
                DeverrouillageActivationStep.NeedsPassword,
                ResumeText: UiVisibleCopy.StatusPassword,
                ShowSecurityBanner: false,
                SecurityBannerText: null,
                ShowPrimaryButton: false,
                PrimaryButtonText: PrimaryActivate,
                ShowPasswordPanel: true,
                PasswordHint: PasswordHint,
                ConsentText: ConsentText,
                ShowAdvanced: true,
                StatusLine: actionMessage,
                Preparing: false),

            DeverrouillageStatusKind.Desactive => new(
                DeverrouillageActivationStep.Ready,
                ResumeText: UiVisibleCopy.StatusOff,
                ShowSecurityBanner: false,
                SecurityBannerText: null,
                ShowPrimaryButton: false,
                PrimaryButtonText: PrimaryActivate,
                ShowPasswordPanel: false,
                PasswordHint: PasswordHint,
                ConsentText: ConsentText,
                ShowAdvanced: true,
                StatusLine: actionMessage ?? ReadyMessage,
                Preparing: false),

            DeverrouillageStatusKind.ActifEtPret => new(
                DeverrouillageActivationStep.Ready,
                ResumeText: UiVisibleCopy.StatusActif,
                ShowSecurityBanner: false,
                SecurityBannerText: null,
                ShowPrimaryButton: false,
                PrimaryButtonText: PrimaryActivate,
                ShowPasswordPanel: false,
                PasswordHint: PasswordHint,
                ConsentText: ConsentText,
                ShowAdvanced: true,
                StatusLine: actionMessage ?? ReadyMessage,
                Preparing: false),

            _ => new(
                DeverrouillageActivationStep.NeedsSetup,
                ResumeText: UiVisibleCopy.StatusNotConfigured,
                ShowSecurityBanner: false,
                SecurityBannerText: null,
                ShowPrimaryButton: true,
                PrimaryButtonText: PrimaryActivate,
                ShowPasswordPanel: false,
                PasswordHint: PasswordHint,
                ConsentText: ConsentText,
                ShowAdvanced: false,
                StatusLine: actionMessage,
                Preparing: false),
        };
    }

    /// <summary>
    /// Après sortie du processus élevé : si succès et mot de passe déjà présent → Ready ;
    /// si succès sans mot de passe → NeedsPassword ; sinon rester NeedsSetup.
    /// </summary>
    public static DeverrouillageActivationStep AfterElevatedExit(
        int exitCode,
        bool passwordAlreadySealed,
        bool wasSecurityUpdate)
    {
        if (exitCode != 0)
            return wasSecurityUpdate
                ? DeverrouillageActivationStep.NeedsSetup
                : DeverrouillageActivationStep.NeedsSetup;
        if (passwordAlreadySealed)
            return DeverrouillageActivationStep.Ready;
        return DeverrouillageActivationStep.NeedsPassword;
    }

    public static bool PrimaryClickStartsElevation(DeverrouillageStatusKind kind) =>
        kind is DeverrouillageStatusKind.ModuleNonInstalle
            or DeverrouillageStatusKind.ModuleMiseAJourDisponible;
}
