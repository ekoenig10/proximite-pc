using ProximitePC.Services.Deverrouillage;

namespace ProximitePC.ViewModels;

/// <summary>Libellés visibles utilisateur (tests : pas de jargon technique).</summary>
public static class UiVisibleCopy
{
    public const string AppAutoStart = "Lancer au démarrage de Windows";
    public const string AppAutoUpdate = "Mises à jour automatiques";
    public const string AppCheckUpdates = "Vérifier les mises à jour";
    public const string AppOpenLogs = "Ouvrir les journaux";
    public const string UnlockSection = "Déverrouillage Windows";
    public const string UnlockToggle = "Déverrouillage automatique";
    public const string UnlockActivate = DeverrouillageActivationFlow.PrimaryActivate;
    public const string UnlockConsent = DeverrouillageActivationFlow.ConsentText;
    public const string UnlockPasswordHint = DeverrouillageActivationFlow.PasswordHint;
    public const string UnlockSave = "Enregistrer";
    public const string UnlockAdvanced = DeverrouillageActivationFlow.AdvancedHeader;
    public const string UnlockChangePassword = "Modifier le mot de passe";
    public const string UnlockTest = "Tester";
    public const string UnlockClearPassword = "Effacer le mot de passe enregistré";
    public const string UnlockUninstall = DeverrouillageActivationFlow.UninstallLabel;
    public const string UnlockReady = DeverrouillageActivationFlow.ReadyMessage;
    public const string UnlockSecurityBanner = DeverrouillageActivationFlow.SecurityBanner;
    public const string TechDetails = "Détails techniques";
    public const string StatusActif = "Actif et prêt";
    public const string StatusPassword = "Mot de passe à enregistrer";
    public const string StatusNotConfigured = "Non configuré";
    public const string StatusSecurityUpdate = "Une mise à jour de sécurité est nécessaire";
    public const string StatusOff = "Désactivé";
    public const string SettingsToggleExpanded = SettingsPanelDecision.ToggleNameExpanded;
    public const string SettingsToggleCollapsed = SettingsPanelDecision.ToggleNameCollapsed;

    public static IEnumerable<string> AllUserFacingLabels()
    {
        yield return AppAutoStart;
        yield return AppAutoUpdate;
        yield return AppCheckUpdates;
        yield return AppOpenLogs;
        yield return UnlockSection;
        yield return UnlockToggle;
        yield return UnlockActivate;
        yield return UnlockConsent;
        yield return UnlockPasswordHint;
        yield return UnlockSave;
        yield return UnlockAdvanced;
        yield return UnlockChangePassword;
        yield return UnlockTest;
        yield return UnlockClearPassword;
        yield return UnlockUninstall;
        yield return UnlockReady;
        yield return UnlockSecurityBanner;
        yield return TechDetails;
        yield return StatusActif;
        yield return StatusPassword;
        yield return StatusNotConfigured;
        yield return StatusSecurityUpdate;
        yield return StatusOff;
        yield return SettingsToggleExpanded;
        yield return SettingsToggleCollapsed;
        yield return SettingsPanelDecision.ToggleToolTipExpanded;
        yield return SettingsPanelDecision.ToggleToolTipCollapsed;
        yield return "Proche";
        yield return "Loin";
        yield return "Téléphone non détecté";
        yield return "Signal intermédiaire";
        yield return "Recherche";
        yield return "Version 1.6.4 · à jour";
        yield return DeverrouillageRegistry.AccessDeniedUserMessage;
        yield return "Mot de passe enregistré.";
        yield return "Cochez la case pour enregistrer votre mot de passe.";
        yield return "autorisation Windows";
    }

    public static string StatusLabel(DeverrouillageStatusKind kind) => kind switch
    {
        DeverrouillageStatusKind.ActifEtPret => StatusActif,
        DeverrouillageStatusKind.MotDePasseAEnregistrer => StatusPassword,
        DeverrouillageStatusKind.ModuleNonInstalle => StatusNotConfigured,
        DeverrouillageStatusKind.ModuleMiseAJourDisponible => StatusSecurityUpdate,
        _ => StatusOff,
    };
}
