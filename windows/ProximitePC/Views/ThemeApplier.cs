using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using ProximitePC.Engine;

namespace ProximitePC.Views;

/// <summary>Applique le theme sombre / clair / systeme aux ressources de l'application.</summary>
public static class ThemeApplier
{
    public static void Apply(UiThemeKind kind)
    {
        bool dark = kind switch
        {
            UiThemeKind.Light => false,
            UiThemeKind.Dark => true,
            _ => IsSystemDark(),
        };
        ApplyDark(dark);
    }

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

    private static void ApplyDark(bool dark)
    {
        var r = Application.Current.Resources;
        if (dark)
        {
            Set(r, "BgBrush", "#12151C");
            Set(r, "PanelBrush", "#1A1F2B");
            Set(r, "Panel2Brush", "#232A3A");
            Set(r, "Panel3Brush", "#2C3548");
            Set(r, "BorderBrush2", "#323C52");
            Set(r, "TextBrush", "#E6EAF2");
            Set(r, "DimBrush", "#8E98AD");
            Set(r, "AccentBrush", "#3D7EA6");
            Set(r, "GreenBrush", "#2A9D8F");
            Set(r, "AmberBrush", "#C48B40");
            Set(r, "RedBrush", "#C04B4B");
            Set(r, "GraphBgBrush", "#0C0F15");
        }
        else
        {
            Set(r, "BgBrush", "#F3F1EC");
            Set(r, "PanelBrush", "#FFFFFF");
            Set(r, "Panel2Brush", "#EEEAE3");
            Set(r, "Panel3Brush", "#E2DDD4");
            Set(r, "BorderBrush2", "#C9C2B6");
            Set(r, "TextBrush", "#1C1A16");
            Set(r, "DimBrush", "#6A645A");
            Set(r, "AccentBrush", "#2F5F7A");
            Set(r, "GreenBrush", "#1F7A6C");
            Set(r, "AmberBrush", "#9A6B28");
            Set(r, "RedBrush", "#A33A3A");
            Set(r, "GraphBgBrush", "#E8E4DC");
        }

        if (Application.Current.MainWindow is Window w)
        {
            w.Background = (Brush)r["BgBrush"];
            w.Foreground = (Brush)r["TextBrush"];
        }
    }

    private static void Set(ResourceDictionary r, string key, string hex)
    {
        var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        brush.Freeze();
        r[key] = brush;
    }
}
