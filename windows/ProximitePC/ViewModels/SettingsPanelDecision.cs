using ProximitePC.Services.Deverrouillage;

namespace ProximitePC.ViewModels;

/// <summary>
/// Panneau de droite (réglages) : déplié / replié — pure, testable.
/// La préférence utilisateur n'est jamais écrasée par l'auto-dépliage.
/// </summary>
public readonly record struct SettingsPanelChrome(
    bool PanelVisible,
    string ToggleContent,
    string ToggleToolTip,
    string ToggleAutomationName,
    double WindowMinWidth,
    double GapColumnWidth,
    double PanelColumnMinWidth,
    bool PanelColumnStar);

/// <summary>Décision d'affichage du panneau Options / réglages (colonne droite).</summary>
public static class SettingsPanelDecision
{
    public const string ToggleNameExpanded = "Réglages ◂";
    public const string ToggleNameCollapsed = "Réglages ▸";
    public const string ToggleToolTipExpanded = "Masquer le panneau des réglages";
    public const string ToggleToolTipCollapsed = "Afficher le panneau des réglages";
    public const string ToggleAutomationExpanded = "Masquer les réglages";
    public const string ToggleAutomationCollapsed = "Afficher les réglages";

    public const double ExpandedWindowMinWidth = 1100;
    public const double CollapsedWindowMinWidth = 640;
    public const double ExpandedPanelMinWidth = 380;
    public const double GapWidth = 24;

    /// <summary>
    /// Affiche le panneau si une action requise force l'ouverture (sauf suppression
    /// manuelle de session), sinon selon la préférence (défaut : déplié).
    /// </summary>
    public static bool ShouldShowPanel(
        bool panneauReglagesReplie,
        bool actionRequise,
        bool autoExpandSuppressedByUser) =>
        (actionRequise && !autoExpandSuppressedByUser) || !panneauReglagesReplie;

    /// <summary>Transition false→true : déplier une fois (réinitialise la suppression).</summary>
    public static bool ActionAppeared(bool wasActionRequise, bool isActionRequise) =>
        !wasActionRequise && isActionRequise;

    /// <summary>
    /// Mot de passe à enregistrer, module manquant, ou message d'échec HKLM / réinstall.
    /// </summary>
    public static bool IsActionRequise(DeverrouillageStatusKind kind, string? actionMessage = null)
    {
        if (kind is DeverrouillageStatusKind.MotDePasseAEnregistrer
                  or DeverrouillageStatusKind.ModuleNonInstalle
                  or DeverrouillageStatusKind.ModuleMiseAJourDisponible)
            return true;
        if (string.IsNullOrWhiteSpace(actionMessage)) return false;
        if (actionMessage.Contains(DeverrouillageRegistry.AccessDeniedUserMessage, StringComparison.OrdinalIgnoreCase))
            return true;
        return actionMessage.Contains("réinstaller", StringComparison.OrdinalIgnoreCase)
            || actionMessage.Contains("mise à jour de sécurité", StringComparison.OrdinalIgnoreCase);
    }

    public static bool TogglePreference(bool currentlyReplie) => !currentlyReplie;

    public static SettingsPanelChrome BuildChrome(bool panelVisible) =>
        panelVisible
            ? new SettingsPanelChrome(
                PanelVisible: true,
                ToggleContent: ToggleNameExpanded,
                ToggleToolTip: ToggleToolTipExpanded,
                ToggleAutomationName: ToggleAutomationExpanded,
                WindowMinWidth: ExpandedWindowMinWidth,
                GapColumnWidth: GapWidth,
                PanelColumnMinWidth: ExpandedPanelMinWidth,
                PanelColumnStar: true)
            : new SettingsPanelChrome(
                PanelVisible: false,
                ToggleContent: ToggleNameCollapsed,
                ToggleToolTip: ToggleToolTipCollapsed,
                ToggleAutomationName: ToggleAutomationCollapsed,
                WindowMinWidth: CollapsedWindowMinWidth,
                GapColumnWidth: 0,
                PanelColumnMinWidth: 0,
                PanelColumnStar: false);
}
