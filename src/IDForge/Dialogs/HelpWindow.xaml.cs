using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;

namespace IDForge.Dialogs;

/// <summary>
/// Help window (UX Pilot redesign): custom title bar, topic pills on the left,
/// content card on the right. Keyboard shortcuts render as key-cap chips;
/// guide/troubleshooting as icon + bold-lead rows.
/// </summary>
public partial class HelpWindow : Window
{
    private static readonly (string Keys, string Action)[] Shortcuts =
    {
        ("Ctrl+1", "New card"), ("Ctrl+2", "Batch"), ("Ctrl+3", "Records"),
        ("Ctrl+,", "Settings"), ("Ctrl+B", "Back up now"), ("Ctrl+F", "Search records"),
        ("Ctrl+Enter", "Issue card"), ("F2", "Edit record"), ("Del", "Delete row / record"),
        ("F5", "Start batch"), ("F1", "Help"),
    };

    private static readonly (string Icon, string Lead, string Body)[] QuickGuide =
    {
        ("\uF1B9", "Issuing a card:",
            "fill in the New card form (or pick a photo), then click Issue card or press Ctrl+Enter. The card image and PDF are saved to the folder chosen in Settings."),
        ("\uF0E8", "Batch:",
            "add rows on the Batch page, fill in name, ID, position and photo for each, then click Approve & Issue to issue them all."),
        ("\uF132", "Backup and restore:",
            "use the backup card in the navigation rail or Settings > Back up to file… / Restore from file…."),
    };

    private static readonly (string Icon, string Lead, string Body)[] Troubleshooting =
    {
        ("\uF07B", "Missing output folder:",
            "issue is blocked until the \"Save cards to\" folder in Settings exists and is writable. Choose a valid folder there."),
        ("\uF073", "Dates:",
            "enter dates as DD/MM/YYYY or pick them from the calendar."),
        ("\uF1DA", "Backup:",
            "automatic backups are kept in the backup folder (Settings > Open backup folder). Restore replaces all card data after backing up the current data first."),
    };

    public HelpWindow()
    {
        InitializeComponent();
        BuildShortcuts();
        LstQuick.ItemsSource = QuickGuide.Select(r => MakeGuideRow(r)).ToList();
        LstTrouble.ItemsSource = Troubleshooting.Select(r => MakeGuideRow(r)).ToList();
        HighlightTab("shortcuts");
    }

    private void Tab_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag }) HighlightTab(tag);
    }

    private void HighlightTab(string tag)
    {
        PanelShortcuts.Visibility = tag == "shortcuts" ? Visibility.Visible : Visibility.Collapsed;
        PanelQuick.Visibility = tag == "quick" ? Visibility.Visible : Visibility.Collapsed;
        PanelTrouble.Visibility = tag == "trouble" ? Visibility.Visible : Visibility.Collapsed;
        foreach (var b in new[] { TabShortcuts, TabQuick, TabTrouble })
        {
            var on = (string)b.Tag == tag;
            b.Background = on ? (Brush)FindResource("AccentBrush") : Brushes.Transparent;
            b.Foreground = on ? (Brush)FindResource("AccentTextBrush")
                              : (Brush)FindResource("SecondaryTextBrush");
            b.FontWeight = on ? FontWeights.Medium : FontWeights.Normal;
        }
    }

    private void BuildShortcuts()
    {
        var first = true;
        foreach (var (keys, action) in Shortcuts)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(132) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var keysPanel = new StackPanel { Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center };
            foreach (var part in keys.Split('+', StringSplitOptions.RemoveEmptyEntries))
            {
                if (keysPanel.Children.Count > 0)
                    keysPanel.Children.Add(new TextBlock
                    { Text = "+", FontSize = 11, Foreground = (Brush)FindResource("SecondaryTextBrush"),
                      VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 3, 0) });
                keysPanel.Children.Add(KeyCap(part.Trim()));
            }
            Grid.SetColumn(keysPanel, 0);
            row.Children.Add(keysPanel);

            var act = new TextBlock { Text = action, FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(act, 1);
            row.Children.Add(act);

            LstShortcuts.Items.Add(new Border
            {
                BorderBrush = (Brush)FindResource("BorderBrush"),
                BorderThickness = new Thickness(0, 0, 0, first ? 0 : 1),
                Padding = new Thickness(0, 10, 0, 10),
                Margin = new Thickness(0, first ? 0 : 0, 0, 0),
                Child = row
            });
            first = false;
        }
    }

    private Border KeyCap(string text)
    {
        return new Border
        {
            MinWidth = 24, Height = 22, Padding = new Thickness(6, 0, 6, 0),
            CornerRadius = new CornerRadius(4),
            BorderBrush = (Brush)FindResource("BorderBrush"),
            BorderThickness = new Thickness(1, 1, 1, 2),
            Background = (Brush)FindResource("PanelLightBrush"),
            Child = new TextBlock
            {
                Text = text, FontSize = 11, FontWeight = FontWeights.Medium,
                FontFamily = new FontFamily("Consolas"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
    }

    private UIElement MakeGuideRow((string Icon, string Lead, string Body) r)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 0) };
        sp.Children.Add(new TextBlock
        {
            Text = r.Icon, FontFamily = (FontFamily)FindResource("IconFont"),
            FontSize = 12, Foreground = (Brush)FindResource("PrimaryBrush"),
            Width = 16, Margin = new Thickness(0, 2, 12, 0)
        });
        var text = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap,
            LineHeight = 19 };
        text.Inlines.Add(new System.Windows.Documents.Run(r.Lead) { FontWeight = FontWeights.SemiBold });
        text.Inlines.Add(new System.Windows.Documents.Run(" " + r.Body));
        sp.Children.Add(new Border { Child = text, Padding = new Thickness(0, 12, 0, 12) });
        return new Border
        {
            BorderBrush = (Brush)FindResource("BorderBrush"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = sp
        };
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        base.OnPreviewKeyDown(e);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
