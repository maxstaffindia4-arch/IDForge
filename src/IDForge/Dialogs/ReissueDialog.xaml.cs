using System.Windows;
using System.Windows.Controls;

namespace IDForge.Dialogs;

/// <summary>
/// Re-issue dialog (UX Pilot redesign): heading + muted sentence, "New print
/// date" field with calendar picker, inline error row, footer
/// Cancel / Adjust photo… / Re-issue. Exposes the validated print date;
/// "Adjust photo…" closes with <see cref="AdjustRequested"/>.
/// </summary>
public partial class ReissueDialog : Window
{
    /// <summary>Validated print date when DialogResult == true.</summary>
    public DateOnly? PrintDate { get; private set; }

    /// <summary>True when the operator chose "Adjust photo…".</summary>
    public bool AdjustRequested { get; private set; }

    private readonly Func<DateOnly, string?> _guard;

    public ReissueDialog(string heading, string body, DateOnly defaultDate,
        Func<DateOnly, string?> guard)
    {
        InitializeComponent();
        FontFamily = (System.Windows.Media.FontFamily)FindResource("AppFontFamily");
        TxtHeading.Text = heading;
        TxtBody.Text = body;
        TxtDate.Text = defaultDate.ToString("d/M/yyyy");
        CalPicker.SelectedDate = defaultDate.ToDateTime(TimeOnly.MinValue);
        CalPicker.DisplayDate = CalPicker.SelectedDate!.Value;
        _guard = guard;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Calendar_Click(object sender, RoutedEventArgs e)
        => PopupCal.IsOpen = !PopupCal.IsOpen;

    private void Cal_Selected(object? sender, SelectionChangedEventArgs e)
    {
        if (CalPicker.SelectedDate is DateTime dt)
        {
            TxtDate.Text = DateOnly.FromDateTime(dt).ToString("d/M/yyyy");
            PopupCal.IsOpen = false;
        }
    }

    private void Reissue_Click(object sender, RoutedEventArgs e)
    {
        if (TryConfirm())
            try { DialogResult = true; } catch (InvalidOperationException) { }
    }

    /// <summary>Validates the typed date; on success sets <see cref="PrintDate"/>.
    /// Split from the click handler so tests can drive it without ShowDialog.</summary>
    internal bool TryConfirm()
    {
        if (!Core.DateInput.TryParse(TxtDate.Text, out var d))
        {
            ShowError("Enter a valid date as dd/MM/yyyy (e.g. 1/7/2027).");
            return false;
        }
        var problem = _guard(d);
        if (problem != null) { ShowError(problem); return false; }
        PnlError.Visibility = Visibility.Collapsed;
        PrintDate = d;
        return true;
    }

    private void ShowError(string msg)
    {
        TxtError.Text = msg;
        PnlError.Visibility = Visibility.Visible;
    }

    private void Adjust_Click(object sender, RoutedEventArgs e)
    {
        AdjustRequested = true;
        try { DialogResult = false; } catch (InvalidOperationException) { }
    }
}
