using Microsoft.Win32;

namespace ProximitePC.Engine;

/// <summary>Demarrage automatique a l'ouverture de session : cle HKCU\...\Run (pas de service, pas de tache planifiee).</summary>
public static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "ProximitePC";

    public static bool IsEnabled()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, writable: false);
            return k?.GetValue(ValueName) is string;
        }
        catch { return false; }
    }

    public static void Set(bool enabled)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
        if (enabled)
        {
            var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Chemin de l'exécutable introuvable.");
            // Nouvelles inscriptions : démarrage caché dans la zone de notification.
            k.SetValue(ValueName, "\"" + exe + "\" --tray", RegistryValueKind.String);
        }
        else
        {
            k.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }
}
