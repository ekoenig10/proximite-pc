using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using ProximitePC.Engine;

namespace ProximitePC.Views;

/// <summary>QR d'appairage : affiche la cle uniquement a la demande, se masque seul apres 90 s,
/// exclu des captures d'ecran.</summary>
public partial class PairingWindow : Window
{
    private const int LifetimeSec = 90;

    private readonly byte[] _key;
    private readonly Func<bool> _isAuthenticated;
    private readonly DispatcherTimer _timer;
    private int _remaining = LifetimeSec;
    private bool _hexVisible;

    public PairingWindow(byte[] key, Func<bool> isAuthenticated)
    {
        InitializeComponent();
        ThemeApplier.ApplyWindowChrome(this);
        WindowHelper.ExcludeFromCapture(this);
        _key = key;
        _isAuthenticated = isAuthenticated;
        QrView.Source = QrImage.Create(DpapiKeyStore.ToPairingText(key), 8, 2);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        Tick();
        Closed += (_, _) =>
        {
            _timer.Stop();
            QrView.Source = null;
            HexText.Text = "";
            Array.Clear(_key); // ne pas laisser la cle en clair dans le tas apres fermeture
        };
    }

    private void Tick()
    {
        if (_isAuthenticated())
        {
            AuthText.Text = "✔ Signal authentifié reçu : le téléphone est appairé.";
            if (TryFindResource("GreenBrush") is Brush green)
                AuthText.Foreground = green;
        }
        CountdownText.Text = $"Ce QR se masque automatiquement dans {_remaining} s.";
        if (_remaining-- <= 0) Close();
    }

    private void Hex_Click(object sender, RoutedEventArgs e)
    {
        _hexVisible = !_hexVisible;
        HexText.Text = _hexVisible ? DpapiKeyStore.ToHex(_key) : "";
        HexText.Visibility = _hexVisible ? Visibility.Visible : Visibility.Collapsed;
        HexButton.Content = _hexVisible ? "Masquer la clé" : "Afficher la clé à saisir à la main";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
