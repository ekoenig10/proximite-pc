using System.Windows;
using ProximitePC.Engine;
using ProximitePC.Views;
using Xunit;

namespace ProximitePC.Tests;

/// <summary>Verifie que les fenetres secondaires (XAML + ressources sombres) se chargent sans exception.</summary>
public class WindowsLoadTests
{
    [Fact]
    public void Fenetres_secondaires_se_chargent()
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try
            {
                var app = new ProximitePC.App();
                app.InitializeComponent();

                var key = new byte[32];
                var pairing = new PairingWindow(key, () => false);
                pairing.Show();
                pairing.UpdateLayout();
                pairing.Close();

                var cal = new CalibrationWindow(new ProximitySettings(), new SampleFeed());
                cal.Show();
                cal.UpdateLayout();
                cal.Close();

                app.Shutdown();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        Assert.True(t.Join(TimeSpan.FromSeconds(60)), "timeout");
        Assert.Null(error);
    }
}
