using System.Windows;
using Paddock.App.Helpers;

namespace Paddock.App.Views;

/// <summary>
/// A themed question ("Move 12 shortcuts into Games?") or notice. Paddock is
/// a tray app with no main window, so a dialog has nothing to sit in front
/// of: it comes up centred and on top, and takes the keyboard — Enter for the
/// highlighted button, Esc to back out.
/// </summary>
public partial class MessageDialog : Window
{
    private bool _confirmed;

    private MessageDialog(string headline, string detail, string confirm, string? cancel, Window? owner)
    {
        InitializeComponent();
        WindowTheme.Follow(this);

        Headline.Text = headline;
        Detail.Text = detail;
        Detail.Visibility = string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;
        ConfirmButton.Content = confirm;

        if (cancel is null)
        {
            // A notice: one button, which Esc presses too.
            CancelButton.Visibility = Visibility.Collapsed;
            ConfirmButton.IsCancel = true;
        }
        else
        {
            CancelButton.Content = cancel;
        }

        if (owner is { IsVisible: true })
        {
            Owner = owner;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
        }

        Loaded += (_, _) =>
        {
            Activate();
            ConfirmButton.Focus();
        };
    }

    /// <summary>Asks a yes-or-no question. True when the user chose <paramref name="confirm"/>.</summary>
    public static bool Confirm(
        string headline,
        string detail = "",
        string confirm = "OK",
        string cancel = "Cancel",
        Window? owner = null)
    {
        var dialog = new MessageDialog(headline, detail, confirm, cancel, owner);
        dialog.ShowDialog();
        return dialog._confirmed;
    }

    /// <summary>Tells the user something and waits for them to dismiss it.</summary>
    public static void Inform(string headline, string detail = "", Window? owner = null)
        => new MessageDialog(headline, detail, "OK", cancel: null, owner).ShowDialog();

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        _confirmed = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
