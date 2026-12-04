using System.Windows;
using System.Windows.Controls;

namespace IDForge.Dialogs;

/// <summary>
/// Issue batch confirmation (dialogs plan §4.1/§9.3, X10): counts new cards
/// vs re-issues; when re-issues are present the operator must tick
/// "I've checked the re-issues…" before Issue enables.
/// </summary>
public partial class IssueBatchDialog : Window
{
    public IssueBatchDialog(string batchName, int total, int newCount, int reissueCount,
        IReadOnlyList<string> reissueNames)
    {
        InitializeComponent();
        FontFamily = (System.Windows.Media.FontFamily)FindResource("AppFontFamily");
        TxtHeading.Text = $"Issue {total} card{(total == 1 ? "" : "s")} from \"{batchName}\"?";
        TxtSentence.Text = "Every approved row is issued. Rows that fail stay in the batch as Failed.";
        TxtNewCount.Text = newCount.ToString();
        var hasReissues = reissueCount > 0;
        if (hasReissues)
        {
            PnlReissue.Visibility = Visibility.Visible;
            TxtReissueCount.Text = reissueCount.ToString();
            ExpReissues.Visibility = Visibility.Visible;
            LstReissues.ItemsSource = reissueNames;
            ChkReissueTick.Visibility = Visibility.Visible;
            ChkReissueTick.Content =
                $"I've checked the re-issues and want to replace those {reissueCount} card{(reissueCount == 1 ? "" : "s")}";
            BtnIssue.Content = $"Issue {total} card{(total == 1 ? "" : "s")}";
            BtnIssue.IsEnabled = false;
            ChkReissueTick.Checked += (_, _) => BtnIssue.IsEnabled = true;
            ChkReissueTick.Unchecked += (_, _) => BtnIssue.IsEnabled = false;
        }
        else
        {
            BtnIssue.Content = $"Issue {total} card{(total == 1 ? "" : "s")}";
        }
        BtnIssue.Click += (_, _) => { DialogResult = true; Close(); };
    }
}
