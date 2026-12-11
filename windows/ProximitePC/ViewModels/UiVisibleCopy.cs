using ProximitePC.Services.Deverrouillage;

namespace ProximitePC.ViewModels;

/// <summary>Libellés visibles utilisateur (tests : pas de jargon technique).</summary>
public static class UiVisibleCopy
{
    public const string AppAutoStart = "Lancer au démarrage de Windows";
    public const string AppAutoUpdate = "Mises à jour automatiques";
    public const string AppCheckUpdates = "Vérifier les mises à jour";
    public const string AppOpenLogs = "Ouvrir les journaux";
    public const string UnlockSection = "Déverrouillage automatique";
    public const string UnlockToggle = "Déverrouillage automatique";
    public const string UnlockInstall = "Installer le module";
    public const string UnlockInstallHint =
        "Installe le module Windows (demande l'autorisation administrateur).";
    public const string UnlockConsent =
        "Enregistrer mon mot de passe Windows pour le déverrouillage automatique";
    public const string UnlockSave = "Enregistrer";
    public const string UnlockAdvanced = "Paramètres avancés";
    public const string UnlockChangePassword = "Modifier le mot de passe";
    public const string UnlockTest = "Tester";
    public const string UnlockClearPassword = "Effacer le mot de passe enregistré";
    public const string UnlockUninstall = "Désinstaller le module";
    public const string TechDetails = "Détails techniques";
    public const string StatusActif = "Actif et prêt";
    public const string StatusPassword = "Mot de passe à enregistrer";
    public const string StatusModule = "Module non installé";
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
        yield return UnlockInstall;
        yield return UnlockInstallHint;
        yield return UnlockConsent;
        yield return UnlockSave;
        yield return UnlockAdvanced;
        yield return UnlockChangePassword;
        yield return UnlockTest;
        yield return UnlockClearPassword;
        yield return UnlockUninstall;
        yield return TechDetails;
        yield return StatusActif;
        yield return StatusPassword;
        yield return StatusModule;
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
    }

    public static string StatusLabel(DeverrouillageStatusKind kind) => kind switch
    {
        DeverrouillageStatusKind.ActifEtPret => StatusActif,
        DeverrouillageStatusKind.MotDePasseAEnregistrer => StatusPassword,
        DeverrouillageStatusKind.ModuleNonInstalle => StatusModule,
        _ => StatusOff,
    };
}
