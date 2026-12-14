using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace ProximitePC.Engine;

/// <summary>
/// Verrou logiciel plein écran noir (comme un vrai lock : opaque, au-dessus, entrées mangées).
/// Fermé au PROCHE, ou par saisie du mot de passe Windows (téléphone mort / batterie).
/// Bloque Win / Alt+Tab / clics vers les apps. Ctrl+Alt+Suppr reste possible (limite Windows).
/// </summary>
public static class SoftLockOverlay
{
    private static SoftLockWindow? _window;

    public static bool IsOpen => _window is { IsVisible: true };

    public static void Show()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            return;
        }

        if (dispatcher.CheckAccess())
        {
            ShowCore();
            return;
        }

        dispatcher.Invoke(ShowCore);
    }

    public static void Hide()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null)
        {
            return;
        }

        if (dispatcher.CheckAccess())
        {
            HideCore();
            return;
        }

        dispatcher.Invoke(HideCore);
    }

    private static void ShowCore()
    {
        SoftLockInputGuard.Install();
        if (_window is null)
        {
            _window = new SoftLockWindow();
        }

        _window.CoverVirtualScreen();
        _window.ResetPasswordUi();
        if (!_window.IsVisible)
        {
            _window.Show();
        }

        _window.ForceForeground();
        _window.StartKeepOnTop();
        _window.FocusPassword();
    }

    private static void HideCore()
    {
        SoftLockInputGuard.Uninstall();
        if (_window is null)
        {
            return;
        }

        _window.StopKeepOnTop();
        _window.ClearPassword();
        // Close (pas Hide) : sinon WPF garde la fenêtre et bloque OnLastWindowClose.
        _window.Close();
        _window = null;
    }

    private sealed class SoftLockWindow : Window
    {
        private readonly PasswordBox _password;
        private readonly TextBlock _error;
        private readonly Button _unlock;
        private DispatcherTimer? _keepOnTop;

        public SoftLockWindow()
        {
            Title = "ProximitePC";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = true;
            AllowsTransparency = false;
            Background = Brushes.Black;
            (_password, _error, _unlock) = BuildFields();
            Content = BuildContent(_password, _error, _unlock);
            PreviewKeyDown += OnPreviewKeyDown;
            SourceInitialized += (_, _) => BindOverlayHwnd();
            Deactivated += (_, _) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (IsVisible)
                    {
                        ForceForeground();
                        FocusPassword();
                    }
                }, DispatcherPriority.Input);
            };
            Closed += (_, _) =>
            {
                StopKeepOnTop();
                SoftLockInputGuard.Uninstall();
            };
        }

        public void StartKeepOnTop()
        {
            _keepOnTop ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _keepOnTop.Tick -= OnKeepOnTopTick;
            _keepOnTop.Tick += OnKeepOnTopTick;
            _keepOnTop.Start();
            ForceForeground();
        }

        public void StopKeepOnTop()
        {
            if (_keepOnTop is null)
            {
                return;
            }

            _keepOnTop.Stop();
            _keepOnTop.Tick -= OnKeepOnTopTick;
        }

        private void OnKeepOnTopTick(object? sender, EventArgs e)
        {
            if (!IsVisible)
            {
                return;
            }

            CoverVirtualScreen();
            ForceForeground(activate: !IsActive);
            BindOverlayHwnd();
        }

        public void CoverVirtualScreen()
        {
            WindowState = WindowState.Normal;
            Left = SystemParameters.VirtualScreenLeft;
            Top = SystemParameters.VirtualScreenTop;
            Width = SystemParameters.VirtualScreenWidth;
            Height = SystemParameters.VirtualScreenHeight;
        }

        public void ForceForeground(bool activate = true)
        {
            CoverVirtualScreen();
            Topmost = false;
            Topmost = true;
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                SoftLockInputGuard.SetOverlayHwnd(hwnd);
                SetWindowPos(
                    hwnd,
                    HwndTopmost,
                    0,
                    0,
                    0,
                    0,
                    SwpNomove | SwpNosize | SwpShowwindow);
                if (activate)
                {
                    SetForegroundWindow(hwnd);
                    Activate();
                }
            }
            else if (activate)
            {
                Activate();
            }
        }

        private void BindOverlayHwnd()
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero)
            {
                SoftLockInputGuard.SetOverlayHwnd(hwnd);
            }
        }

        public void ResetPasswordUi()
        {
            ClearPassword();
            _error.Text = string.Empty;
            _unlock.IsEnabled = true;
        }

        public void ClearPassword()
        {
            _password.Clear();
        }

        public void FocusPassword()
        {
            Dispatcher.BeginInvoke(() => _password.Focus(), DispatcherPriority.Input);
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                TryUnlockWithPassword();
                e.Handled = true;
            }
        }

        private void TryUnlockWithPassword()
        {
            var pwd = _password.Password;
            _error.Text = string.Empty;
            if (string.IsNullOrEmpty(pwd))
            {
                _error.Text = "Saisis ton mot de passe Windows.";
                return;
            }

            _unlock.IsEnabled = false;
            try
            {
                if (!VerifyWindowsPassword(pwd))
                {
                    _error.Text = "Mot de passe incorrect.";
                    ClearPassword();
                    FocusPassword();
                    return;
                }

                Hide();
            }
            finally
            {
                SecureClear(pwd);
                _unlock.IsEnabled = true;
            }
        }

        private static bool VerifyWindowsPassword(string password)
        {
            var user = Environment.UserName;
            var domain = Environment.UserDomainName;
            const int logonNetwork = 3;
            const int providerDefault = 0;
            if (!LogonUser(user, domain, password, logonNetwork, providerDefault, out var token))
            {
                return false;
            }

            CloseHandle(token);
            return true;
        }

        private static void SecureClear(string s)
        {
            _ = s.Length;
        }

        private (PasswordBox password, TextBlock error, Button unlock) BuildFields()
        {
            var password = new PasswordBox
            {
                Width = 320,
                FontSize = 18,
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 28, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Background = new SolidColorBrush(Color.FromRgb(28, 28, 28)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(70, 70, 70)),
                CaretBrush = Brushes.White,
            };
            var error = new TextBlock
            {
                Text = string.Empty,
                FontSize = 14,
                Foreground = new SolidColorBrush(Color.FromRgb(255, 120, 120)),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 10, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 420,
            };
            var unlock = new Button
            {
                Content = "Déverrouiller",
                FontSize = 16,
                Padding = new Thickness(18, 10, 18, 10),
                Margin = new Thickness(0, 18, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                Background = new SolidColorBrush(Color.FromRgb(40, 48, 58)),
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
            };
            unlock.Click += (_, _) => TryUnlockWithPassword();
            return (password, error, unlock);
        }

        private static Grid BuildContent(PasswordBox password, TextBlock error, Button unlock)
        {
            var title = new TextBlock
            {
                Text = "PC verrouillé",
                FontSize = 32,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            var hint = new TextBlock
            {
                Text = "Rapproche le téléphone, ou saisis ton mot de passe Windows.",
                FontSize = 16,
                Foreground = new SolidColorBrush(Color.FromRgb(180, 190, 200)),
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 16, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 480,
            };

            var stack = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            stack.Children.Add(title);
            stack.Children.Add(hint);
            stack.Children.Add(password);
            stack.Children.Add(error);
            stack.Children.Add(unlock);

            var root = new Grid { Background = Brushes.Black };
            root.Children.Add(stack);
            return root;
        }

        private static readonly IntPtr HwndTopmost = new(-1);
        private const uint SwpNosize = 0x0001;
        private const uint SwpNomove = 0x0002;
        private const uint SwpShowwindow = 0x0040;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(
            IntPtr hWnd,
            IntPtr hWndInsertAfter,
            int x,
            int y,
            int cx,
            int cy,
            uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool LogonUser(
            string lpszUsername,
            string lpszDomain,
            string lpszPassword,
            int dwLogonType,
            int dwLogonProvider,
            out IntPtr phToken);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);
    }
}
