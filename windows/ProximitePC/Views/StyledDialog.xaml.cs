using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using ProximitePC.Engine;

namespace ProximitePC.Views;

/// <summary>Dialogue modal WPF (thème sombre/clair) — remplace MessageBox natif.</summary>
public partial class StyledDialog : Window
{
    private StyledDialogResult _result;
    private readonly StyledDialogButtons _buttons;

    private StyledDialog(string titre, string message, StyledDialogKind kind, StyledDialogButtons buttons)
    {
        InitializeComponent();
        _buttons = buttons;
        _result = StyledDialogLogic.CancelOrSecondaryResult(buttons);

        Title = titre;
        TitleText.Text = titre;
        MessageText.Text = message;

        KindGlyph.Text = StyledDialogLogic.Glyph(kind);
        var brushKey = StyledDialogLogic.AccentBrushKey(kind);
        if (TryFindResource(brushKey) is Brush accent)
            KindBadge.Background = accent;

        AutomationProperties.SetName(this, StyledDialogLogic.AutomationKindName(kind) + " — " + titre);

        var (primary, secondary) = StyledDialogLogic.ButtonLabels(buttons);
        PrimaryButton.Content = primary;
        if (secondary is null)
        {
            SecondaryButton.Visibility = Visibility.Collapsed;
            PrimaryButton.IsCancel = true;
        }
        else
        {
            SecondaryButton.Content = secondary;
            SecondaryButton.Visibility = Visibility.Visible;
        }

        Loaded += (_, _) =>
        {
            WindowHelper.ApplyDarkTitleBar(this, dark: true);
            PrimaryButton.Focus();
        };
    }

    /// <summary>
    /// Affiche le dialogue (thread UI ou marshaling Dispatcher).
    /// Owner null / caché / minimisé → centre écran.
    /// </summary>
    public static StyledDialogResult Show(
        Window? owner,
        string titre,
        string message,
        StyledDialogKind kind = StyledDialogKind.Info,
        StyledDialogButtons buttons = StyledDialogButtons.Ok)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
            return dispatcher.Invoke(() => ShowCore(owner, titre, message, kind, buttons));
        return ShowCore(owner, titre, message, kind, buttons);
    }

    public static StyledDialogResult ShowInfo(Window? owner, string titre, string message) =>
        Show(owner, titre, message, StyledDialogKind.Info);

    public static StyledDialogResult ShowWarning(Window? owner, string titre, string message) =>
        Show(owner, titre, message, StyledDialogKind.Avertissement);

    public static StyledDialogResult ShowError(Window? owner, string titre, string message) =>
        Show(owner, titre, message, StyledDialogKind.Erreur);

    public static StyledDialogResult ShowQuestion(Window? owner, string titre, string message) =>
        Show(owner, titre, message, StyledDialogKind.Question, StyledDialogButtons.OuiNon);

    private static StyledDialogResult ShowCore(
        Window? owner,
        string titre,
        string message,
        StyledDialogKind kind,
        StyledDialogButtons buttons)
    {
        var dlg = new StyledDialog(titre, message, kind, buttons);
        bool centerScreen = StyledDialogLogic.ShouldCenterOnScreen(
            owner is null,
            owner?.IsVisible == true,
            owner?.WindowState == WindowState.Minimized);

        if (!centerScreen && owner is not null)
        {
            dlg.Owner = owner;
            dlg.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        dlg.ShowDialog();
        return dlg._result;
    }

    private void Primary_Click(object sender, RoutedEventArgs e)
    {
        _result = StyledDialogLogic.PrimaryResult(_buttons);
        DialogResult = true;
    }

    private void Secondary_Click(object sender, RoutedEventArgs e)
    {
        _result = StyledDialogLogic.CancelOrSecondaryResult(_buttons);
        DialogResult = false;
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _result = StyledDialogLogic.CancelOrSecondaryResult(_buttons);
            DialogResult = false;
            e.Handled = true;
        }
    }
}
