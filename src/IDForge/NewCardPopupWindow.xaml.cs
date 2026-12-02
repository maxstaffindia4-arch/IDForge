using System.Windows;

namespace IDForge;

/// <summary>
/// Popup host for the New card form (records parity plan §5.3, D9/D13).
/// The MainWindow reparents its PageNewCard grid into this window so the
/// popup is literally the same layout; all handlers stay on MainWindow.
/// </summary>
public partial class NewCardPopupWindow : Window
{
    public NewCardPopupWindow()
    {
        InitializeComponent();
    }
}
