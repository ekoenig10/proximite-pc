using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ProximitePC.Engine;

/// <summary>
/// Bloque bascule clavier/souris pendant le verrou logiciel.
/// Fail-open : sans HWND armé, aucune entrée n'est mangée (évite PC mort si overlay rate).
/// Urgence : Ctrl+Shift+Alt+K appelle <see cref="EmergencyUnlock"/> (retrait hooks + soft lock).
/// Ctrl+Alt+Suppr reste une limite Winlogon.
/// </summary>
internal static class SoftLockInputGuard
{
    private const int WhKeyboardLl = 13;
    private const int WhMouseLl = 14;
    private const int WmKeyDown = 0x0100;
    private const int WmSysKeyDown = 0x0104;
    private const int LlkhfAltdown = 0x20;

    private const int VkTab = 0x09;
    private const int VkEscape = 0x1B;
    private const int VkSpace = 0x20;
    private const int VkK = 0x4B;
    private const int VkLshift = 0xA0;
    private const int VkRshift = 0xA1;
    private const int VkLwin = 0x5B;
    private const int VkRwin = 0x5C;
    private const int VkLcontrol = 0xA2;
    private const int VkRcontrol = 0xA3;
    private const int VkLmenu = 0xA4;
    private const int VkRmenu = 0xA5;
    private const int VkF4 = 0x73;
    private const int VkLeft = 0x25;
    private const int VkUp = 0x26;
    private const int VkRight = 0x27;
    private const int VkDown = 0x28;

    private const int GaRoot = 2;

    private static IntPtr _keyboardHook;
    private static IntPtr _mouseHook;
    private static LowLevelKeyboardProc? _keyboardProc;
    private static LowLevelMouseProc? _mouseProc;
    private static IntPtr _overlayHwnd;
    private static bool _armed;

    /// <summary>Appelé depuis le hook (thread pool) — doit dispatcher vers l'UI.</summary>
    public static Action? EmergencyUnlock { get; set; }

    public static bool IsArmed => _armed && _overlayHwnd != IntPtr.Zero;

    public static void SetOverlayHwnd(IntPtr hwnd) => _overlayHwnd = hwnd;

    /// <summary>Installe les hooks seulement si un HWND overlay valide est fourni.</summary>
    public static void Arm(IntPtr overlayHwnd)
    {
        if (overlayHwnd == IntPtr.Zero)
        {
            return;
        }

        _overlayHwnd = overlayHwnd;
        _armed = true;
        InstallHooksIfNeeded();
    }

    public static void Disarm()
    {
        _armed = false;
        Uninstall();
    }

    public static void Uninstall()
    {
        _armed = false;
        if (_keyboardHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
        }

        if (_mouseHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }

        _keyboardProc = null;
        _mouseProc = null;
        _overlayHwnd = IntPtr.Zero;
    }

    private static void InstallHooksIfNeeded()
    {
        if (_keyboardHook != IntPtr.Zero)
        {
            return;
        }

        using var cur = Process.GetCurrentProcess();
        using var mod = cur.MainModule;
        var hMod = GetModuleHandle(mod?.ModuleName);

        _keyboardProc = KeyboardHookCallback;
        _mouseProc = MouseHookCallback;
        _keyboardHook = SetWindowsHookEx(WhKeyboardLl, _keyboardProc, hMod, 0);
        _mouseHook = SetWindowsHookEx(WhMouseLl, _mouseProc, hMod, 0);
    }

    private static IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (wParam == (IntPtr)WmKeyDown || wParam == (IntPtr)WmSysKeyDown))
        {
            var info = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
            if (IsEmergencyChord(info))
            {
                try
                {
                    EmergencyUnlock?.Invoke();
                }
                catch
                {
                    // fail-open : au pire on mangera la touche
                }

                return (IntPtr)1;
            }

            if (_armed && ShouldBlockKey(info))
            {
                return (IntPtr)1;
            }
        }

        return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private static IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        // Fail-open : pas d'overlay armé → ne jamais manger la souris (régression 1.8.3).
        if (!_armed || _overlayHwnd == IntPtr.Zero)
        {
            return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        if (nCode >= 0 && IsBlockingMouseMessage(unchecked((int)wParam.ToInt64())))
        {
            var info = Marshal.PtrToStructure<MsllHookStruct>(lParam);
            if (!IsPointOnOverlay(info.Pt))
            {
                return (IntPtr)1;
            }
        }

        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    /// <summary>Clics / molette hors overlay = mangés. Move libre.</summary>
    internal static bool IsBlockingMouseMessage(int msg) =>
        msg is >= 0x0201 and <= 0x020E;

    /// <summary>Ctrl+Shift+Alt+K — sortie de secours soft lock.</summary>
    internal static bool IsEmergencyChord(KbdLlHookStruct info)
    {
        if (info.VkCode != VkK)
        {
            return false;
        }

        var ctrl = IsDown(VkLcontrol) || IsDown(VkRcontrol);
        var shift = IsDown(VkLshift) || IsDown(VkRshift);
        var alt = (info.Flags & LlkhfAltdown) != 0
            || IsDown(VkLmenu)
            || IsDown(VkRmenu);
        return ctrl && shift && alt;
    }

    internal static bool ShouldBlockKey(KbdLlHookStruct info)
    {
        var vk = info.VkCode;
        var alt = (info.Flags & LlkhfAltdown) != 0
            || IsDown(VkLmenu)
            || IsDown(VkRmenu);
        var ctrl = IsDown(VkLcontrol) || IsDown(VkRcontrol);
        var shift = IsDown(VkLshift) || IsDown(VkRshift);
        var win = IsDown(VkLwin) || IsDown(VkRwin);

        // Touche Windows + toute combo Win+… (D, Tab, …) — max lock.
        // L'urgence Ctrl+Shift+Alt+K est testée AVANT (KeyboardHookCallback).
        if (vk is VkLwin or VkRwin)
        {
            return true;
        }

        if (win)
        {
            return true;
        }

        if (vk == VkTab && alt)
        {
            return true;
        }

        if (vk == VkEscape && (alt || ctrl))
        {
            return true;
        }

        if (vk == VkEscape && ctrl && shift)
        {
            return true;
        }

        if (vk == VkF4 && alt)
        {
            return true;
        }

        if (alt && vk is VkSpace or VkLeft or VkUp or VkRight or VkDown)
        {
            return true;
        }

        return false;
    }

    private static bool IsPointOnOverlay(Point pt)
    {
        if (_overlayHwnd == IntPtr.Zero)
        {
            return true; // fail-open côté appelant déjà géré ; ne pas mentir ici
        }

        var hit = WindowFromPoint(pt);
        if (hit == IntPtr.Zero)
        {
            return false;
        }

        var root = GetAncestor(hit, GaRoot);
        return root == _overlayHwnd || hit == _overlayHwnd;
    }

    private static bool IsDown(int vKey) => (GetAsyncKeyState(vKey) & 0x8000) != 0;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    internal struct KbdLlHookStruct
    {
        public int VkCode;
        public int ScanCode;
        public int Flags;
        public int Time;
        public IntPtr DwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MsllHookStruct
    {
        public Point Pt;
        public int MouseData;
        public int Flags;
        public int Time;
        public IntPtr DwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(Point point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, int flags);
}
