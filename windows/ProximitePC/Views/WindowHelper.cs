using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ProximitePC.Views;

/// <summary>Barre de titre sombre/claire, exclusion capture (appairage), capture fenetre seule.</summary>
public static class WindowHelper
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out RectNative rect, int size);

    [DllImport("user32.dll")]
    private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint affinity);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hwnd, out RectNative lpRect);

    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaExtendedFrameBounds = 9;
    private const uint WdaExcludeFromCapture = 0x11;
    private const uint PwRenderFullContent = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    private struct RectNative
    {
        public int Left, Top, Right, Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    public static void ApplyDarkTitleBar(Window w, bool dark = true)
    {
        void Apply()
        {
            try
            {
                var hwnd = new WindowInteropHelper(w).Handle;
                if (hwnd == IntPtr.Zero) return;
                int on = dark ? 1 : 0;
                _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref on, sizeof(int));
            }
            catch
            {
                // cosmetique uniquement
            }
        }

        if (w.IsLoaded) Apply();
        else w.SourceInitialized += (_, _) => Apply();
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

    /// <summary>
    /// Capture la fenêtre seule (DwmGetWindowAttribute + PrintWindow), jamais l'écran entier.
    /// </summary>
    public static bool TryCaptureWindowPng(Window w, string path)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd == IntPtr.Zero) return false;

        RectNative bounds;
        if (DwmGetWindowAttribute(hwnd, DwmwaExtendedFrameBounds, out bounds, Marshal.SizeOf<RectNative>()) != 0
            || bounds.Width <= 0 || bounds.Height <= 0)
        {
            if (!GetClientRect(hwnd, out bounds) || bounds.Width <= 0 || bounds.Height <= 0)
                return false;
        }

        using var bmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            var hdc = g.GetHdc();
            try
            {
                if (!PrintWindow(hwnd, hdc, PwRenderFullContent))
                {
                    g.ReleaseHdc(hdc);
                    hdc = IntPtr.Zero;
                    return false;
                }
            }
            finally
            {
                if (hdc != IntPtr.Zero) g.ReleaseHdc(hdc);
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        bmp.Save(path, ImageFormat.Png);
        return true;
    }
}
