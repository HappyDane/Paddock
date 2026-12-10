using System.Windows;
using System.Windows.Input;
using Paddock.App.Helpers;
using Paddock.App.ViewModels;
using Paddock.Core.Services;
using Paddock.Shell;

namespace Paddock.App.Views;

/// <summary>
/// Paddock's settings — the nearest thing it has to a main window. Only one
/// is ever open; asking again brings it forward. It is not modal: changes
/// apply at once, so the paddocks behind it can be tried while it is open.
/// </summary>
public partial class SettingsWindow : Window
{
    private static SettingsWindow? _open;

    private readonly SettingsViewModel _viewModel;

    private SettingsWindow()
    {
        InitializeComponent();
        WindowTheme.Follow(this);

        // Never taller than the screen it opens on; the content scrolls.
        Height = Math.Max(MinHeight, Math.Min(Height, SystemParameters.WorkArea.Height - 40));

        _viewModel = new SettingsViewModel((App)Application.Current);
        DataContext = _viewModel;

        Closed += (_, _) =>
        {
            _viewModel.EndRecordingHotkey(null);
            _viewModel.Flush();
            _open = null;
        };
    }

    /// <summary>Opens Settings, or brings the open one to the front.</summary>
    public static void ShowOrActivate()
    {
        if (_open is { } existing)
        {
            if (existing.WindowState == WindowState.Minimized)
                existing.WindowState = WindowState.Normal;

            existing.Activate();
            return;
        }

        _open = new SettingsWindow();
        _open.Show();
        _open.Activate();
    }

    // --- The keyboard shortcut: click it, then press the new one ---

    private void Hotkey_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.IsRecordingHotkey)
            _viewModel.EndRecordingHotkey(null);
        else
            _viewModel.BeginRecordingHotkey();
    }

    private void Hotkey_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
        => _viewModel.EndRecordingHotkey(null);

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_viewModel.IsRecordingHotkey)
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }

            return;
        }

        // While recording, every key belongs to the recorder.
        e.Handled = true;

        // Alt combinations arrive as "system" keys.
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.Escape)
        {
            _viewModel.EndRecordingHotkey(null);
            return;
        }

        // Not a usable shortcut yet (a modifier on its own, a bare letter): keep listening.
        if (HotkeyService.Format(Keyboard.Modifiers, key) is { } hotkey)
            _viewModel.EndRecordingHotkey(hotkey);
    }

    private void AutoOrganize_Click(object sender, RoutedEventArgs e) => AutoOrganizeWindow.ShowFor(null);

    private void Guide_Click(object sender, RoutedEventArgs e) => WelcomeWindow.ShowGuide(firstRun: false);

    private void Log_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = AppPaths.LogFile,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            Log.Error("Could not open the log.", ex);
        }
    }
}
