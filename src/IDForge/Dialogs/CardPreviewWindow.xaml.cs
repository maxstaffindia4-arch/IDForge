using System.Windows;
using System.Windows.Media.Imaging;

namespace IDForge.Dialogs;

/// <summary>
/// Full-size preview of a stored card image (records parity D20): the PNG on
/// disk is our own card render, shown letterboxed at the window's size.
/// </summary>
public partial class CardPreviewWindow : Window
{
    public CardPreviewWindow(string imagePath, string title)
    {
        InitializeComponent();
        Title = $"Card preview — {title}";
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.UriSource = new Uri(imagePath);
        bmp.EndInit();
        ImgCard.Source = bmp;
    }
}
