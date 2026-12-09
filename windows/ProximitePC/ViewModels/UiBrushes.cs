using System.Windows.Media;

namespace ProximitePC.ViewModels;

public static class UiBrushes
{
    public static readonly SolidColorBrush Green = new(Color.FromRgb(0x3D, 0xDC, 0x84));
    public static readonly SolidColorBrush Amber = new(Color.FromRgb(0xFF, 0xB0, 0x20));
    public static readonly SolidColorBrush Red = new(Color.FromRgb(0xFF, 0x5C, 0x5C));
    public static readonly SolidColorBrush Gray = new(Color.FromRgb(0x8E, 0x98, 0xAD));

    static UiBrushes()
    {
        Green.Freeze();
        Amber.Freeze();
        Red.Freeze();
        Gray.Freeze();
    }
}