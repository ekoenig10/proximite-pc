using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ProximitePC.Views;

/// <summary>Barre de titre sombre et exclusion de la capture d'ecran (fenetre d'appairage).</summary>
public static class WindowHelper
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);

    private const int DwmwaUseImmersiveDarkMode = 20;
    private const uint WdaExcludeFromCapture = 0x11;

    public static void ApplyDarkTitleBar(Window w)
    {
        w.SourceInitialized += (_, _) =>
        {
            try
            {
                var hwnd = new WindowInteropHelper(w).Handle;
                int on = 1;
                DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref on, sizeof(int));
            }
            catch
            {
                // cosmetique uniquement
            }
        };
    }

    public static void ExcludeFromCapture(Window w)
    {
        w.SourceInitialized += (_, _) =>
        {
            try
            {
                SetWindowDisplayAffinity(new WindowInteropHelper(w).Handle, WdaExcludeFromCapture);
            }
            catch
            {
                // non bloquant
            }
        };
    }
}
