using System.Windows;
using System.Windows.Controls;

namespace IDForge.Controls;

/// <summary>
/// Caption button inside the shared chrome title bar (Themes/Chrome.xaml).
/// Tag selects the action: "min" | "max" | "close". The maximise button's
/// glyph tracks the owner window's WindowState (maximise <-> restore).
/// </summary>
public class ChromeButton : Button
{
    private const string GlyphMaximize = "\uF2D0";
    private const string GlyphRestore = "\uF2D2";

    /// <summary>When true the hover/pressed fill is the destructive red
    /// (close button). Set in XAML or via the ChromeButtonStyle triggers.</summary>
    public static readonly DependencyProperty IsCloseProperty =
        DependencyProperty.Register(nameof(IsClose), typeof(bool), typeof(ChromeButton),
            new PropertyMetadata(false));
    public bool IsClose
    {
        get => (bool)GetValue(IsCloseProperty);
        set => SetValue(IsCloseProperty, value);
    }

    private Window? _window;

    public ChromeButton()
    {
        IsTabStop = false;
        Focusable = false;
        Loaded += (_, _) => HookWindow();
    }

    private void HookWindow()
    {
        var w = Window.GetWindow(this);
        if (w == null || ReferenceEquals(w, _window)) return;
        if (_window != null) _window.StateChanged -= Window_StateChanged;
        _window = w;
        _window.StateChanged += Window_StateChanged;
        // Fixed-size dialogs get a close-only caption: minimise and
        // maximise/restore would be dead buttons on a NoResize window.
        if (w.ResizeMode == ResizeMode.NoResize && Tag is "min" or "max")
            Visibility = Visibility.Collapsed;
        if (Tag as string == "max") UpdateMaxGlyph();
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        if (Tag as string == "max") UpdateMaxGlyph();
    }

    private void UpdateMaxGlyph()
    {
        if (_window != null)
            Content = _window.WindowState == WindowState.Maximized ? GlyphRestore : GlyphMaximize;
    }

    protected override void OnClick()
    {
        PerformAction();
        base.OnClick();
    }

    /// <summary>Runs the caption action for this button's Tag. Internal so
    /// tests can drive it without synthesizing input events.</summary>
    internal void PerformAction()
    {
        var w = Window.GetWindow(this) ?? _window;
        if (w != null)
        {
            switch (Tag as string)
            {
                case "min":
                    w.WindowState = WindowState.Minimized;
                    break;
                case "max":
                    w.WindowState = w.WindowState == WindowState.Maximized
                        ? WindowState.Normal : WindowState.Maximized;
                    break;
                case "close":
                    w.Close();
                    break;
            }
        }
    }
}
