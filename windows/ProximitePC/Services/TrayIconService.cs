using System.Drawing;
using System.IO;
using System.Reflection;
using ProximitePC.Engine;

namespace ProximitePC.Services;

/// <summary>
/// Icône zone de notification (NotifyIcon WinForms). Pas d'ambiguïté WPF :
/// types Forms qualifiés ; usings implicites Forms retirés dans le csproj.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly System.Windows.Forms.NotifyIcon _notify;
    private readonly System.Windows.Forms.ToolStripMenuItem _stateItem;
    private readonly System.Windows.Forms.ToolStripMenuItem _realModeItem;
    private readonly Icon _icon;
    private bool _disposed;
    private bool _balloonShownThisSession;

    public event Action? OpenRequested;
    public event Action? QuitRequested;
    public event Action<bool>? RealModeToggleRequested;

    public TrayIconService()
    {
        _icon = LoadAppIcon();
        _notify = new System.Windows.Forms.NotifyIcon
        {
            Icon = _icon,
            Visible = true,
            Text = TrayPresentation.Tooltip(null, false),
        };

        var menu = new System.Windows.Forms.ContextMenuStrip();
        var open = new System.Windows.Forms.ToolStripMenuItem(TrayPresentation.OpenLabel);
        open.Click += (_, _) => OpenRequested?.Invoke();

        _stateItem = new System.Windows.Forms.ToolStripMenuItem(TrayPresentation.MenuStateLine(null))
        {
            Enabled = false,
        };

        _realModeItem = new System.Windows.Forms.ToolStripMenuItem(TrayPresentation.RealModeLabel)
        {
            CheckOnClick = true,
        };
        _realModeItem.Click += (_, _) => RealModeToggleRequested?.Invoke(_realModeItem.Checked);

        var quit = new System.Windows.Forms.ToolStripMenuItem(TrayPresentation.QuitLabel);
        quit.Click += (_, _) => QuitRequested?.Invoke();

        menu.Items.Add(open);
        menu.Items.Add(_stateItem);
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add(_realModeItem);
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add(quit);
        _notify.ContextMenuStrip = menu;

        _notify.DoubleClick += (_, _) => OpenRequested?.Invoke();
        _notify.MouseClick += (_, e) =>
        {
            if (e.Button == System.Windows.Forms.MouseButtons.Left)
                OpenRequested?.Invoke();
        };
    }

    public void Update(ProximityState? etat, bool realMode)
    {
        if (_disposed) return;
        _notify.Text = TruncateTooltip(TrayPresentation.Tooltip(etat, realMode));
        _stateItem.Text = TrayPresentation.MenuStateLine(etat);
        if (_realModeItem.Checked != realMode)
            _realModeItem.Checked = realMode;
    }

    public void ShowFirstHideBalloonOnce()
    {
        if (_disposed || _balloonShownThisSession) return;
        _balloonShownThisSession = true;
        _notify.BalloonTipTitle = TrayPresentation.FirstHideBalloonTitle;
        _notify.BalloonTipText = TrayPresentation.FirstHideBalloonText;
        _notify.BalloonTipIcon = System.Windows.Forms.ToolTipIcon.Info;
        _notify.ShowBalloonTip(4000);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            _notify.Visible = false;
            _notify.Dispose();
        }
        catch { /* idempotent */ }
        try { _icon.Dispose(); } catch { /* idempotent */ }
    }

    private static Icon LoadAppIcon()
    {
        var asm = Assembly.GetExecutingAssembly();
        const string name = "ProximitePC.Assets.ProximitePC.ico";
        var stream = asm.GetManifestResourceStream(name);
        if (stream is not null)
            return new Icon(stream);

        // Repli : fichier à côté de l'exe / BaseDirectory (dev).
        var path = Path.Combine(AppContext.BaseDirectory, "Assets", "ProximitePC.ico");
        if (File.Exists(path))
            return new Icon(path);

        // Dernier recours : icône système (évite plantage tray).
        return SystemIcons.Application;
    }

    private static string TruncateTooltip(string text) =>
        text.Length <= 63 ? text : text[..60] + "…";
}
