using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace IDForge.Dialogs;

/// <summary>
/// Full-size preview of a stored card image (records parity D20, UX Pilot
/// redesign): dot-grid stage, letterboxed card with shadow, footer caption.
/// </summary>
public partial class CardPreviewWindow : Window
{
    private readonly string _name;

    public CardPreviewWindow(string imagePath, string title)
    {
        InitializeComponent();
        _name = title;
        TxtTitle.Text = $"Card preview — {title}";
        TxtFooter.Text = $"{title}  |  Esc to close";
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(imagePath);
            bmp.EndInit();
            ImgCard.Source = bmp;
        }
        catch
        {
            StageCard.Visibility = Visibility.Collapsed;
            PnlFallback.Visibility = Visibility.Visible;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        base.OnPreviewKeyDown(e);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
