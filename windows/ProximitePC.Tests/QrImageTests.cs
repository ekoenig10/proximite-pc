using System.Windows.Media.Imaging;
using ProximitePC.Engine;
using ProximitePC.Views;
using Xunit;

namespace ProximitePC.Tests;

public class QrImageTests
{
    [Fact]
    public void Le_qr_est_genere_carre_avec_zone_calme_blanche()
    {
        var key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
        var bmp = QrImage.Create(DpapiKeyStore.ToPairingText(key), 6, 4);
        Assert.Equal(bmp.PixelWidth, bmp.PixelHeight);
        Assert.True(bmp.PixelWidth >= 21 * 6);

        var pixels = new byte[bmp.PixelWidth * bmp.PixelHeight];
        bmp.CopyPixels(pixels, bmp.PixelWidth, 0);
        // coin haut-gauche = zone calme blanche ; il existe des modules noirs
        Assert.Equal(255, pixels[0]);
        Assert.Contains((byte)0, pixels);
    }

    [Fact]
    public void Export_png_pour_verification_externe_si_demande()
    {
        var dir = Environment.GetEnvironmentVariable("PROXPC_QR_DIR");
        if (string.IsNullOrEmpty(dir)) return; // outil de diagnostic : inactif par defaut
        Directory.CreateDirectory(dir);
        foreach (var (name, text) in new[]
        {
            ("apk.png", "https://github.com/exemple/proximite-pc/releases/latest/download/ProximitePC.apk"),
            ("pairing-test.png", "PXK1:AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8"),
        })
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(QrImage.Create(text, 8, 4)));
            using var fs = File.Create(Path.Combine(dir, name));
            enc.Save(fs);
        }
    }
}
