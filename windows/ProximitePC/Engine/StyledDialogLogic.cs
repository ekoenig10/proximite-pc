namespace ProximitePC.Engine;

public enum StyledDialogKind
{
    Info,
    Succes,
    Avertissement,
    Erreur,
    Question,
}

public enum StyledDialogButtons
{
    Ok,
    OkAnnuler,
    OuiNon,
}

public enum StyledDialogResult
{
    Ok,
    Annuler,
    Oui,
    Non,
}

/// <summary>
/// Choix kind → couleurs / libellés / résultat par défaut / centrage.
/// Testable sans UI WPF.
/// </summary>
public static class StyledDialogLogic
{
    public static string AccentBrushKey(StyledDialogKind kind) => kind switch
    {
        StyledDialogKind.Succes => "GreenBrush",
        StyledDialogKind.Avertissement => "AmberBrush",
        StyledDialogKind.Erreur => "RedBrush",
        StyledDialogKind.Question => "AccentBrush",
        _ => "AccentBrush",
    };

    public static string Glyph(StyledDialogKind kind) => kind switch
    {
        StyledDialogKind.Succes => "✓",
        StyledDialogKind.Avertissement => "!",
        StyledDialogKind.Erreur => "✕",
        StyledDialogKind.Question => "?",
        _ => "i",
    };

    public static string AutomationKindName(StyledDialogKind kind) => kind switch
    {
        StyledDialogKind.Succes => "Succès",
        StyledDialogKind.Avertissement => "Avertissement",
        StyledDialogKind.Erreur => "Erreur",
        StyledDialogKind.Question => "Question",
        _ => "Information",
    };

    /// <summary>Bouton principal (Entrée), secondaire, tertiaire éventuel.</summary>
    public static (string Primary, string? Secondary) ButtonLabels(StyledDialogButtons buttons) =>
        buttons switch
        {
            StyledDialogButtons.OuiNon => ("Oui", "Non"),
            StyledDialogButtons.OkAnnuler => ("OK", "Annuler"),
            _ => ("OK", null),
        };

    public static StyledDialogResult PrimaryResult(StyledDialogButtons buttons) =>
        buttons switch
        {
            StyledDialogButtons.OuiNon => StyledDialogResult.Oui,
            _ => StyledDialogResult.Ok,
        };

    public static StyledDialogResult CancelOrSecondaryResult(StyledDialogButtons buttons) =>
        buttons switch
        {
            StyledDialogButtons.OuiNon => StyledDialogResult.Non,
            StyledDialogButtons.OkAnnuler => StyledDialogResult.Annuler,
            _ => StyledDialogResult.Ok,
        };

    /// <summary>
    /// Centre sur l'écran si pas de propriétaire visible (tray / null / minimisé).
    /// </summary>
    public static bool ShouldCenterOnScreen(bool ownerNull, bool ownerVisible, bool ownerMinimized) =>
        ownerNull || !ownerVisible || ownerMinimized;
}
