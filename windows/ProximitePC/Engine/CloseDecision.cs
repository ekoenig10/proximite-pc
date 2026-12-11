namespace ProximitePC.Engine;

/// <summary>Décision de fermeture de la fenêtre principale (pure, testable).</summary>
public enum CloseAction
{
    /// <summary>Masquer dans la zone de notification ; moteur inchangé.</summary>
    HideToTray,
    /// <summary>Arrêt propre de l'application.</summary>
    Exit,
}

/// <summary>
/// Règles : croix / fermeture utilisateur → tray ; Quitter, fin de session Windows,
/// arrêt auto-maj ou Shutdown interne → quitter vraiment (jamais bloquer Windows).
/// </summary>
public static class CloseDecision
{
    public static CloseAction ForClose(bool isExiting, bool sessionEnding) =>
        isExiting || sessionEnding ? CloseAction.Exit : CloseAction.HideToTray;
}
