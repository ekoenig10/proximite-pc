using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ProximitePC.Engine;

/// <summary>
/// Bloque les raccourcis de bascule (Win, Alt+Tab, Ctrl+Esc, …) pendant le verrou logiciel.
/// Impossible de bloquer Ctrl+Alt+Suppr (SAS Winlogon) en mode utilisateur.
/// </summary>
internal static class SoftLockInputGuard
{
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmSysKeyDown = 0x0104;
    private const int LlkhfAltdown = 0x20;

    private const int VkTab = 0x09;
    private const int VkEscape = 0x1B;
    private const int VkLshift = 0xA0;
    private const int VkRshift = 0xA1;
    private const int VkLwin = 0x5B;
    private const int VkRwin = 0x5C;
    private const int VkLcontrol = 0xA2;
    private const int VkRcontrol = 0xA3;
    private const int VkF4 = 0x73;

    private static IntPtr _hook;
    private static LowLevelKeyboardProc? _proc;

    public static void Install()
    {
        if (_hook != IntPtr.Zero)
        {
            return;
        }

        _proc = HookCallback;
        using var cur = Process.GetCurrentProcess();
        using var mod = cur.MainModule;
        var hMod = GetModuleHandle(mod?.ModuleName);
        _hook = SetWindowsHookEx(WhKeyboardLl, _proc, hMod, 0);
    }

    public static void Uninstall()
    {
        if (_hook == IntPtr.Zero)
        {
            return;
        }

        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _proc = null;
    }

    private static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (wParam == (IntPtr)WmKeyDown || wParam == (IntPtr)WmSysKeyDown))
        {
            var info = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
            if (ShouldBlock(info))
            {
                return (IntPtr)1;
            }
        }

        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private static bool ShouldBlock(KbdLlHookStruct info)
    {
        var vk = info.VkCode;
        var alt = (info.Flags & LlkhfAltdown) != 0;
        var ctrl = IsDown(VkLcontrol) || IsDown(VkRcontrol);
        var shift = IsDown(VkLshift) || IsDown(VkRshift);

        if (vk is VkLwin or VkRwin)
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

        // Ctrl+Shift+Esc → Gestionnaire des tâches
        if (vk == VkEscape && ctrl && shift)
        {
            return true;
        }

        if (vk == VkF4 && alt)
        {
            return true;
        }

        return false;
    }

    private static bool IsDown(int vKey) => (GetAsyncKeyState(vKey) & 0x8000) != 0;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public int VkCode;
        public int ScanCode;
        public int Flags;
        public int Time;
        public IntPtr DwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);
}
