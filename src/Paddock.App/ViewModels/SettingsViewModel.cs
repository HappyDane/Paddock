using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Threading;
using Paddock.Core.Models;
using Paddock.Core.Services;

namespace Paddock.App.ViewModels;

/// <summary>One entry in a drop-down: the value settings.json stores, and what the user reads.</summary>
public sealed record Choice(string Value, string Label)
{
    /// <summary>What a screen reader calls the entry.</summary>
    public override string ToString() => Label;
}

/// <summary>
/// The Settings window. Every change takes effect — and is saved — straight
/// away; there is no OK button to forget.
/// </summary>
public class SettingsViewModel : INotifyPropertyChanged
{
    private readonly App _app;
    private readonly SettingsService _service;

    /// <summary>A slider sends a value with every step; write the file once it settles.</summary>
    private readonly DispatcherTimer _saveSoon;

    private bool _isRecordingHotkey;

    public SettingsViewModel(App app)
    {
        _app = app;
        _service = app.Settings;

        _saveSoon = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _saveSoon.Tick += (_, _) => SaveNow();
    }

    private AppSettings Settings => _service.Settings;

    public IReadOnlyList<Choice> Themes { get; } =
    [
        new("dark", "Dark"),
        new("light", "Light"),
        new("system", "Match Windows"),
    ];

    public IReadOnlyList<Choice> RollUpModes { get; } =
    [
        new("click", "On double-click"),
        new("hover", "On hover"),
    ];

    public string VersionText => $"Paddock {App.VersionText}";

    // --- General ---

    public bool StartWithWindows
    {
        get => Settings.StartWithWindows;
        set
        {
            Settings.StartWithWindows = value;
            SaveNow();
            _app.StartupManager.SetStartupEnabled(value);
            OnPropertyChanged();
        }
    }

    public string GlobalTheme
    {
        get => Themes.Any(t => t.Value == Settings.GlobalTheme) ? Settings.GlobalTheme : "dark";
        set
        {
            if (string.IsNullOrEmpty(value) || value == Settings.GlobalTheme)
                return;

            Settings.GlobalTheme = value;
            SaveNow();
            _app.ApplyTheme(value);
            OnPropertyChanged();
        }
    }

    // --- Showing and hiding ---

    public bool QuickHideEnabled
    {
        get => Settings.QuickHideEnabled;
        set
        {
            Settings.QuickHideEnabled = value;
            SaveNow();
            _app.ConfigureHotkey();
            OnPropertyChanged();
            HotkeyChanged();
        }
    }

    /// <summary>The shortcut as the button shows it — or the prompt, while a new one is being pressed.</summary>
    public string HotkeyText => _isRecordingHotkey ? "Press a shortcut…" : Settings.QuickHideHotkey;

    public bool IsRecordingHotkey
    {
        get => _isRecordingHotkey;
        private set
        {
            _isRecordingHotkey = value;
            OnPropertyChanged();
            HotkeyChanged();
        }
    }

    /// <summary>Says so when the shortcut is wanted but another program has it.</summary>
    public string HotkeyDetail
    {
        get
        {
            if (_isRecordingHotkey)
                return "Hold Ctrl, Alt or Win and press a key. Esc keeps the current one.";

            if (Settings.QuickHideEnabled && !_app.HotkeyActive)
                return $"{Settings.QuickHideHotkey} is in use by another program. Choose a different shortcut.";

            return "Hides and shows your paddocks from any program";
        }
    }

    public bool HotkeyHasProblem => !_isRecordingHotkey && Settings.QuickHideEnabled && !_app.HotkeyActive;

    /// <summary>
    /// The user clicked the shortcut to change it. The current one is let go
    /// meanwhile, so pressing it again can be recorded instead of acted on.
    /// </summary>
    public void BeginRecordingHotkey()
    {
        if (!Settings.QuickHideEnabled)
            return;

        Settings.QuickHideEnabled = false;
        _app.ConfigureHotkey();
        Settings.QuickHideEnabled = true;
        IsRecordingHotkey = true;
    }

    /// <summary>Ends recording: with a new shortcut, or (null) keeping the old one.</summary>
    public void EndRecordingHotkey(string? hotkey)
    {
        if (!_isRecordingHotkey)
            return;

        if (hotkey is not null)
        {
            Settings.QuickHideHotkey = hotkey;
            SaveNow();
        }

        _app.ConfigureHotkey();
        IsRecordingHotkey = false;
    }

    private void HotkeyChanged()
    {
        OnPropertyChanged(nameof(HotkeyText));
        OnPropertyChanged(nameof(HotkeyDetail));
        OnPropertyChanged(nameof(HotkeyHasProblem));
    }

    public bool DoubleClickToHide
    {
        get => Settings.DoubleClickToHide;
        set
        {
            Settings.DoubleClickToHide = value;
            SaveNow();
            _app.ConfigureDesktopGestures();
            OnPropertyChanged();
        }
    }

    public bool QuickHideDesktopIcons
    {
        get => Settings.QuickHideDesktopIcons;
        set { Settings.QuickHideDesktopIcons = value; SaveNow(); OnPropertyChanged(); }
    }

    // --- Arranging ---

    public bool DrawOnDesktop
    {
        get => Settings.DrawOnDesktop;
        set
        {
            Settings.DrawOnDesktop = value;
            SaveNow();
            _app.ConfigureDesktopGestures();
            OnPropertyChanged();
        }
    }

    public bool SnapEnabled
    {
        get => Settings.SnapEnabled;
        set { Settings.SnapEnabled = value; SaveNow(); OnPropertyChanged(); }
    }

    public double IntelligentSpacing
    {
        get => Settings.IntelligentSpacing;
        set { Settings.IntelligentSpacing = Math.Round(value); SaveSoon(); OnPropertyChanged(); }
    }

    public string RollUpExpandMode
    {
        get => RollUpModes.Any(m => m.Value == Settings.RollUpExpandMode) ? Settings.RollUpExpandMode : "click";
        set
        {
            if (string.IsNullOrEmpty(value))
                return;

            Settings.RollUpExpandMode = value;
            SaveNow();
            OnPropertyChanged();
        }
    }

    // --- New paddocks ---

    public bool DefaultFrostedGlass
    {
        get => Settings.DefaultFrostedGlass;
        set { Settings.DefaultFrostedGlass = value; SaveNow(); OnPropertyChanged(); }
    }

    public double DefaultOpacity
    {
        get => Settings.DefaultOpacity;
        set { Settings.DefaultOpacity = Math.Round(value, 2); SaveSoon(); OnPropertyChanged(); }
    }

    public double DefaultCornerRadius
    {
        get => Settings.DefaultCornerRadius;
        set { Settings.DefaultCornerRadius = Math.Round(value); SaveSoon(); OnPropertyChanged(); }
    }

    /// <summary>Writes anything still waiting — call when the window closes.</summary>
    public void Flush()
    {
        if (_saveSoon.IsEnabled)
            SaveNow();
    }

    private void SaveSoon()
    {
        _saveSoon.Stop();
        _saveSoon.Start();
    }

    private void SaveNow()
    {
        _saveSoon.Stop();
        _service.Save();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
