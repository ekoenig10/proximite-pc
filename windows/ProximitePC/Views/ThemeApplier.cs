using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using ProximitePC.Engine;

namespace ProximitePC.Views;

/// <summary>Applique le theme sombre / clair / systeme aux ressources de l'application.</summary>
public static class ThemeApplier
{
    public static void Apply(UiThemeKind kind) => ApplyDark(IsDark(kind));

    public static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var v = key?.GetValue("AppsUseLightTheme");
            if (v is int i) return i == 0;
        }
        catch { /* defaut sombre */ }
        return true;
    }

    /// <summary>True si le thème appliqué (ou système) est sombre.</summary>
    public static bool IsDark(UiThemeKind kind) => kind switch
    {
        UiThemeKind.Light => false,
        UiThemeKind.Dark => true,
        _ => IsSystemDark(),
    };

    /// <summary>
    /// Force fond/texte + barre de titre sur une fenêtre (les styles TargetType Window
    /// ne suffisent pas toujours sous Win11 : client area blanc + texte clair).
    /// </summary>
    public static void ApplyWindowChrome(Window window, UiThemeKind? kind = null)
    {
        var r = Application.Current.Resources;
        // Dialogues AllowsTransparency (StyledDialog) : ne pas écraser le fond Transparent.
        if (!window.AllowsTransparency && r["BgBrush"] is Brush bg)
        {
            window.Background = bg;
        }

        if (r["TextBrush"] is Brush fg)
        {
            window.Foreground = fg;
        }

        bool dark = kind is { } k
            ? IsDark(k)
            : r["BgBrush"] is SolidColorBrush scb && scb.Color.R < 128;

        WindowHelper.ApplyDarkTitleBar(window, dark);
    }

    private static void ApplyDark(bool dark)
    {
        var r = Application.Current.Resources;
        if (dark)
        {
            // Fond #1C1C1C, surfaces #2B2B2B, bordure #3A3A3A ; accent #4CC2FF
            Set(r, "BgBrush", "#1C1C1C");
            Set(r, "PanelBrush", "#2B2B2B");
            Set(r, "Panel2Brush", "#333333");
            Set(r, "Panel3Brush", "#3A3A3A");
            Set(r, "BorderBrush2", "#3A3A3A");
            Set(r, "TextBrush", "#F3F3F3");
            Set(r, "DimBrush", "#C2C2C2");
            Set(r, "AccentBrush", "#4CC2FF");
            Set(r, "GreenBrush", "#3DDC84");
            Set(r, "AmberBrush", "#FFB020");
            Set(r, "RedBrush", "#FF6B6B");
            Set(r, "GraphBgBrush", "#141414");
            Set(r, "GraphAxisBrush", "#C2C2C2");
            Set(r, "GraphGridBrush", "#40FFFFFF");
            // Bandes graphe ≤ 6 % : vert/rouge d'état purs ; milieu transparent (pas d'ambre → brun).
            Set(r, "GraphBandProcheBrush", "#0F3DDC84");
            Set(r, "GraphBandMidBrush", "#00000000");
            Set(r, "GraphBandLoinBrush", "#0FFF6B6B");
            Set(r, "FieldBgBrush", "#333333");
            Set(r, "PrimaryBgBrush", "#0078D4");
            Set(r, "PrimaryBorderBrush", "#4CC2FF");
            Set(r, "ScrollThumbBrush", "#5A5A5A");
            Set(r, "CaretBrush", "#F3F3F3");
        }
        else
        {
            // Fond #F3F3F3, surfaces #FFFFFF, bordure #E5E5E5 ; accent #0067C0 ; pas de beige/menthe
            Set(r, "BgBrush", "#F3F3F3");
            Set(r, "PanelBrush", "#FFFFFF");
            Set(r, "Panel2Brush", "#FFFFFF");
            Set(r, "Panel3Brush", "#F3F3F3");
            Set(r, "BorderBrush2", "#E5E5E5");
            Set(r, "TextBrush", "#1A1A1A");
            Set(r, "DimBrush", "#5C5C5C");
            Set(r, "AccentBrush", "#0067C0");
            Set(r, "GreenBrush", "#0F7B0F");
            Set(r, "AmberBrush", "#9A6700");
            Set(r, "RedBrush", "#C42B1C");
            Set(r, "GraphBgBrush", "#FFFFFF");
            Set(r, "GraphAxisBrush", "#5C5C5C");
            Set(r, "GraphGridBrush", "#33000000");
            Set(r, "GraphBandProcheBrush", "#0F0F7B0F");
            Set(r, "GraphBandMidBrush", "#00000000");
            Set(r, "GraphBandLoinBrush", "#0FC42B1C");
            Set(r, "FieldBgBrush", "#FFFFFF");
            Set(r, "PrimaryBgBrush", "#0067C0");
            Set(r, "PrimaryBorderBrush", "#0067C0");
            Set(r, "ScrollThumbBrush", "#BDBDBD");
            Set(r, "CaretBrush", "#1A1A1A");
        }

        // Forcer toutes les fenêtres ouvertes (Win11 ignore parfois le Style TargetType=Window).
        foreach (Window w in Application.Current.Windows)
        {
            ApplyWindowChrome(w, dark ? UiThemeKind.Dark : UiThemeKind.Light);
        }
    }

    private static void Set(ResourceDictionary r, string key, string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        r[key] = brush;
    }
}
