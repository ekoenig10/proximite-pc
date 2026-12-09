using System.Windows.Media;
using System.Windows.Media.Imaging;
using QRCoder;

namespace ProximitePC.Views;

/// <summary>Genere un QR code (noir sur blanc) en BitmapSource, sans System.Drawing.</summary>
public static class QrImage
{
    public static BitmapSource Create(string text, int pixelsPerModule = 8, int quietModules = 4)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var matrix = data.ModuleMatrix;
        int n = matrix.Count;
        int size = (n + 2 * quietModules) * pixelsPerModule;
        var pixels = new byte[size * size];
        Array.Fill(pixels, (byte)255);

        for (int row = 0; row < n; row++)
        {
            for (int col = 0; col < n; col++)
            {
                if (!matrix[row][col]) continue;
                int x0 = (col + quietModules) * pixelsPerModule;
                int y0 = (row + quietModules) * pixelsPerModule;
                for (int dy = 0; dy < pixelsPerModule; dy++)
                {
                    int offset = (y0 + dy) * size + x0;
                    for (int dx = 0; dx < pixelsPerModule; dx++) pixels[offset + dx] = 0;
                }
            }
        }

        var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Gray8, null, pixels, size);
        bmp.Freeze();
        return bmp;
    }
}
