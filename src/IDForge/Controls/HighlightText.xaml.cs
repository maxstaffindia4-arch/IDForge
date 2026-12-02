using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace IDForge.Controls;

/// <summary>
/// TextBlock that renders <see cref="Text"/> with every case-insensitive
/// occurrence of <see cref="Highlight"/> marked by a translucent primary
/// background (records-grid match highlighting, parity plan §4.3).
/// </summary>
public partial class HighlightText : UserControl
{
    private static readonly SolidColorBrush HighlightBg =
        new(Color.FromArgb(0x33, 0x3B, 0x82, 0xF6));

    public static readonly DependencyProperty TextProperty =
        DependencyProperty.Register(nameof(Text), typeof(string), typeof(HighlightText),
            new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender,
                OnValueChanged));

    public static readonly DependencyProperty HighlightProperty =
        DependencyProperty.Register(nameof(Highlight), typeof(string), typeof(HighlightText),
            new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender,
                OnValueChanged));

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((HighlightText)d).Rebuild();

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string Highlight
    {
        get => (string)GetValue(HighlightProperty);
        set => SetValue(HighlightProperty, value);
    }

    public HighlightText()
    {
        InitializeComponent();
        Loaded += (_, _) => Rebuild();
    }

    private void Rebuild()
    {
        if (Txt == null) return;
        Txt.Inlines.Clear();
        var text = Text ?? "";
        var term = (Highlight ?? "").Trim();
        if (term.Length == 0 || text.Length == 0)
        {
            Txt.Inlines.Add(new Run(text));
            return;
        }
        var idx = 0;
        while (idx < text.Length)
        {
            var hit = text.IndexOf(term, idx, StringComparison.OrdinalIgnoreCase);
            if (hit < 0) break;
            if (hit > idx) Txt.Inlines.Add(new Run(text[idx..hit]));
            Txt.Inlines.Add(new Run(text.Substring(hit, term.Length)) { Background = HighlightBg });
            idx = hit + term.Length;
        }
        if (idx < text.Length) Txt.Inlines.Add(new Run(text[idx..]));
    }
}
