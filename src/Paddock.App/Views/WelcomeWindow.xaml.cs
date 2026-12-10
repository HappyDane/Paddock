using System.Windows;
using Paddock.App.Helpers;

namespace Paddock.App.Views;

/// <summary>
/// How Paddock is used, on one page: shown once to a new user, and from the
/// tray menu and Settings ("Quick Guide") whenever it is wanted again. Only
/// one is ever open.
/// </summary>
public partial class WelcomeWindow : Window
{
    private static WelcomeWindow? _open;

    private readonly App _app;

    private WelcomeWindow(bool firstRun)
    {
        InitializeComponent();
        WindowTheme.Follow(this);

        // On a small screen the guide scrolls rather than run off the bottom.
        MaxHeight = SystemParameters.WorkArea.Height - 24;

        _app = (App)Application.Current;
        var settings = _app.Settings.Settings;

        if (!firstRun)
        {
            Heading.Text = "Quick Guide";
            Subheading.Text = "Everything Paddock does, on one page.";
        }

        // Say what is true on this machine: the shortcut may be changed or off.
        var ways = new List<string>();
        if (settings.DoubleClickToHide)
            ways.Add("double-click an empty spot on the desktop");
        if (_app.HotkeyActive)
            ways.Add($"press {settings.QuickHideHotkey}");
        ways.Add("use the tray menu");

        var how = ways.Count == 1
            ? ways[0]
            : string.Join(", ", ways.Take(ways.Count - 1)) + " or " + ways[^1];

        HideText.Text = char.ToUpperInvariant(how[0]) + how[1..]
            + " to hide your paddocks"
            + (settings.QuickHideDesktopIcons ? " and desktop icons" : "")
            + ". Do it again to bring them back.";

        TrayText.Text =
            "Its icon in the taskbar's corner has new paddocks, Settings and Exit. "
            + $"Icons in paddocks are ordinary files in {_app.IconStore.StoreRoot} — nothing is ever deleted, "
            + "and Restore All Icons to Desktop puts everything back.";

        StartupSwitch.IsChecked = settings.StartWithWindows;

        Closed += (_, _) => _open = null;
    }

    /// <summary>Shows the guide, or brings the open one to the front.</summary>
    public static void ShowGuide(bool firstRun)
    {
        if (_open is { } existing)
        {
            existing.Activate();
            return;
        }

        _open = new WelcomeWindow(firstRun);
        _open.Show();
        _open.Activate();
    }

    private void Startup_Click(object sender, RoutedEventArgs e)
    {
        var enabled = StartupSwitch.IsChecked == true;

        _app.Settings.Settings.StartWithWindows = enabled;
        _app.Settings.Save();
        _app.StartupManager.SetStartupEnabled(enabled);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Draw_Click(object sender, RoutedEventArgs e)
    {
        Close();
        _app.Host?.CreatePaddockInteractive();
    }
}
