namespace ProximitePC.Engine;

/// <summary>Libellés français de l'icône / menu tray (purs, sans UI).</summary>
public static class TrayPresentation
{
    public static string StateLabel(ProximityState? etat) => etat switch
    {
        ProximityState.Proche => "Proche",
        ProximityState.Hesitant => "Hésitant",
        ProximityState.Loin => "Loin",
        ProximityState.Perdu => "Perdu",
        ProximityState.Recherche => "Recherche",
        _ => "Recherche",
    };

    /// <summary>Tooltip court (limite pratique NotifyIcon ~63 caractères).</summary>
    public static string Tooltip(ProximityState? etat, bool realMode)
    {
        string mode = realMode ? "Mode réel" : "Simulation";
        return $"ProximitePC — {StateLabel(etat)} · {mode}";
    }

    public static string MenuStateLine(ProximityState? etat) =>
        "État : " + StateLabel(etat);

    public const string OpenLabel = "Ouvrir ProximitePC";
    public const string RealModeLabel = "Mode réel (verrouille le PC)";
    public const string QuitLabel = "Quitter";
    public const string FirstHideBalloonTitle = "ProximitePC";
    public const string FirstHideBalloonText = "ProximitePC continue dans la zone de notification";
}
