using System.Reflection;
using System.Windows;
using Microsoft.Win32;
using Paddock.App.Services;
using Paddock.Core.Services;
using Paddock.Shell;

namespace Paddock.App;

public partial class App : Application, ITrayCommands
{
    /// <summary>Per-user name, so Paddock still runs once per session on a shared machine.</summary>
    private const string SingleInstanceMutexName = @"Local\Paddock.SingleInstance";

    /// <summary>Set by a second copy of Paddock, to tell the running one "the user asked for you".</summary>
    private const string ActivateEventName = @"Local\Paddock.Activate";

    private TrayIcon? _tray;
    private System.Threading.EventWaitHandle? _activateEvent;
    private System.Threading.RegisteredWaitHandle? _activateWait;

    /// <summary>The heartbeat and the crash watchdog that keep Paddock running.</summary>
    private Supervision? _supervision;
    private HotkeyService? _hotkeys;
    private System.Threading.Mutex? _instanceMutex;

    public SettingsService Settings { get; private set; } = null!;
    public PaddockManager PaddockManager { get; private set; } = null!;
    public LayoutEngine LayoutEngine { get; private set; } = null!;
    public DesktopIconService DesktopIconService { get; private set; } = null!;
    public IconStore IconStore { get; private set; } = null!;
    public IconExtractor IconExtractor { get; private set; } = null!;
    public ShellHookService ShellHookService { get; private set; } = null!;
    public StartupManager StartupManager { get; private set; } = null!;

    /// <summary>Whether the dark theme is showing — as chosen, or as Windows is set when following it.</summary>
    internal bool IsDarkTheme { get; private set; } = true;

    /// <summary>The theme was switched: windows with a title bar re-colour it.</summary>
    internal event Action? ThemeChanged;

    /// <summary>
    /// The quick-hide hotkey is registered and working. False when it is
    /// turned off, or when another program already owns the combination.
    /// </summary>
    internal bool HotkeyActive { get; private set; }

    /// <summary>What this build calls itself: "1.2.0", or "1.2.0-rc.1" for a release candidate.</summary>
    internal static string VersionText
    {
        get
        {
            // Not AssemblyName.Version, which is numbers only and so cannot
            // tell a candidate from the release. The SDK adds "+<commit>".
            var version = typeof(App).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            return string.IsNullOrEmpty(version) ? "?" : version.Split('+')[0];
        }
    }

    /// <summary>Owns the live paddock windows.</summary>
    internal PaddockHost? Host { get; private set; }

    /// <summary>The desktop mouse hook: right-drag to draw, double-click to hide.</summary>
    private DesktopGestureService? _gestures;

    /// <summary>Right-drag on the desktop to draw a paddock.</summary>
    private DesktopDrawController? _drawController;

    /// <summary>Routes new desktop items into paddocks by the user's rules.</summary>
    internal AutoOrganizeController? AutoOrganize { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // The watchdog, --restore-all and the elevated helper never get here:
        // Program.Main runs those before WPF loads.
        InstallCrashHandlers();
        Log.Info($"Paddock starting (v{VersionText}).");

        if (!ClaimSingleInstance())
        {
            // A second copy would draw a duplicate set of paddocks and fight the
            // first one over settings.json. Starting Paddock again is still a
            // request to see it, so pass that on to the copy that is running.
            Log.Info("Another instance is already running — asking it to show itself, and exiting.");
            SignalRunningInstance();
            Shutdown();
            return;
        }

        ListenForSecondLaunch();

        // From here on, a crash or a freeze brings Paddock back: while it is
        // not running, the icons in paddocks are not on the desktop.
        _supervision = new Supervision(e.Args);
        var restarts = _supervision.Restarts;

        // Services
        Settings = new SettingsService();
        DesktopIconService = new DesktopIconService();
        IconStore = DesktopIconService.CreateIconStore();
        PaddockManager = new PaddockManager(Settings, IconStore, DesktopIconService.CreateSharedDesktopRemover(_supervision.Waits));
        LayoutEngine = new LayoutEngine();
        IconExtractor = new IconExtractor();
        ShellHookService = new ShellHookService();
        StartupManager = new StartupManager();

        ApplyTheme(Settings.Settings.GlobalTheme);
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        // Sync the startup registry entry with the persisted setting
        StartupManager.SetStartupEnabled(Settings.Settings.StartWithWindows);

        // Save layout when Windows is shutting down or the user logs off
        SessionEnding += (_, _) => PaddockManager.SaveLayout();

        _tray = new TrayIcon(this, IsDarkTheme);

        if (restarts > 0)
        {
            Log.Info($"Paddock was restarted after a crash (restart {restarts}).");
            Notify("Paddock restarted", "Paddock stopped unexpectedly and has started again. Your paddocks are back.");
        }

        Host = new PaddockHost(this);
        Host.Start();

        _gestures = new DesktopGestureService();
        _gestures.DesktopDoubleClicked += () => Dispatcher.BeginInvoke(() => TogglePaddocks());
        _drawController = new DesktopDrawController(this, _gestures);
        ConfigureDesktopGestures();

        AutoOrganize = new AutoOrganizeController(this);
        AutoOrganize.Refresh();

        ConfigureHotkey();

        Welcome(restarted: restarts > 0);
    }

    /// <summary>
    /// With no paddocks there is nothing on screen at all. The first time,
    /// say hello and show how Paddock is used; after that, a short note from
    /// the tray is enough to say it is running.
    /// </summary>
    private void Welcome(bool restarted)
    {
        var settings = Settings.Settings;
        var hasPaddocks = Host is { PaddockCount: > 0 };

        if (!settings.WelcomeShown)
        {
            settings.WelcomeShown = true;
            Settings.Save();

            // Someone who already has paddocks knows what they are for.
            if (!hasPaddocks && !restarted)
            {
                Views.WelcomeWindow.ShowGuide(firstRun: true);
                return;
            }
        }

        if (!hasPaddocks && !restarted)
            ShowNoPaddocksHint();
    }

    /// <summary>Lets a second launch of Paddock.exe reach this one (see <see cref="OnSecondLaunch"/>).</summary>
    private void ListenForSecondLaunch()
    {
        try
        {
            _activateEvent = new System.Threading.EventWaitHandle(
                initialState: false,
                System.Threading.EventResetMode.AutoReset,
                ActivateEventName);

            _activateWait = System.Threading.ThreadPool.RegisterWaitForSingleObject(
                _activateEvent,
                (_, _) => Dispatcher.BeginInvoke(OnSecondLaunch),
                state: null,
                millisecondsTimeOutInterval: -1,
                executeOnlyOnce: false);
        }
        catch (Exception ex)
        {
            // Not essential: a second launch then simply does nothing, as before.
            Log.Warn($"Could not listen for a second launch: {ex.Message}");
        }
    }

    private static void SignalRunningInstance()
    {
        try
        {
            if (System.Threading.EventWaitHandle.TryOpenExisting(ActivateEventName, out var running))
            {
                // The user started *this* copy, so only it may come to the
                // front: hand that on, or Settings opens behind their windows.
                WindowStyles.LetAnotherProcessTakeForeground();

                using (running)
                    running.Set();
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not reach the running Paddock: {ex.Message}");
        }
    }

    /// <summary>
    /// The user started Paddock while it was already running — most likely
    /// because nothing visible happened the first time. Show them something:
    /// their paddocks if those were hidden, and the Settings window.
    /// </summary>
    private void OnSecondLaunch()
    {
        Log.Info("Paddock was started again while running: showing Settings.");

        if (Host is { PaddocksHidden: true } host)
            host.SetPaddocksVisible(true);

        OpenSettings();
    }

    /// <summary>
    /// Takes the single-instance lock, or reports that someone else holds it.
    /// </summary>
    private bool ClaimSingleInstance()
    {
        try
        {
            _instanceMutex = new System.Threading.Mutex(initiallyOwned: true, SingleInstanceMutexName, out var isFirst);

            if (isFirst)
                return true;

            _instanceMutex.Dispose();
            _instanceMutex = null;
            return false;
        }
        catch (Exception ex)
        {
            // Better to run than to refuse over a lock we could not take.
            Log.Warn($"Could not check for another instance: {ex.Message}");
            return true;
        }
    }

    /// <summary>
    /// A tray app has no window to show an error in, so an unhandled exception
    /// would simply make Paddock vanish. Anything that escapes a UI callback is
    /// logged and swallowed — a failed drop or menu click should never take the
    /// whole app (and the user's paddocks) down with it.
    /// </summary>
    private void InstallCrashHandlers()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("Unhandled exception on the UI thread.", args.Exception);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
                Log.Error("Unhandled exception (terminating).", exception);
            else
                Log.Error($"Unhandled non-exception fault: {args.ExceptionObject}");
        };

        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error("Unobserved task exception.", args.Exception);
            args.SetObserved();
        };
    }

    /// <summary>
    /// Swaps the active theme dictionary. Called at startup and whenever the
    /// setting changes, so the choice in Settings actually takes effect.
    /// "system" follows the Windows setting for apps, also while Paddock runs.
    /// </summary>
    internal void ApplyTheme(string theme)
    {
        var dark = IsDark(theme);
        var path = dark ? "Resources/Themes/Dark.xaml" : "Resources/Themes/Light.xaml";
        var dictionary = new ResourceDictionary { Source = new Uri(path, UriKind.Relative) };

        // The theme supplies colours; Controls.xaml (menus, tooltips, the
        // controls in Paddock's windows) uses them and must stay merged
        // whichever theme is active.
        Resources.MergedDictionaries.Clear();
        Resources.MergedDictionaries.Add(dictionary);
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("Resources/Controls.xaml", UriKind.Relative),
        });

        IsDarkTheme = dark;
        _tray?.ApplyTheme(dark);
        ThemeChanged?.Invoke();
    }

    private static bool IsFollowingSystem(string theme)
        => string.Equals(theme, "system", StringComparison.OrdinalIgnoreCase);

    private static bool IsDark(string theme)
    {
        if (IsFollowingSystem(theme))
            return !SystemTheme.AppsUseLightTheme();

        return !string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Windows was switched between light and dark: follow it, if that is the setting.</summary>
    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General)
            return;

        Dispatcher.BeginInvoke(() =>
        {
            var theme = Settings.Settings.GlobalTheme;

            if (IsFollowingSystem(theme) && IsDark(theme) != IsDarkTheme)
                ApplyTheme(theme);
        });
    }

    /// <summary>A short notice from the tray icon.</summary>
    internal void Notify(string title, string text) => _tray?.Notify(title, text);

    /// <summary>
    /// With no paddocks there is nothing on screen at all, so point the user at
    /// how to make one rather than leaving them wondering whether it started.
    /// </summary>
    private void ShowNoPaddocksHint()
        => Notify(
            "Paddock is running",
            Settings.Settings.DrawOnDesktop
                ? "Hold the right mouse button on an empty part of the desktop and drag out an area."
                : "Right-click this icon and choose \"New Paddock…\", then drag an area on the desktop.");

    /// <summary>
    /// Registers the quick-hide hotkey as Settings say — or lets go of it.
    /// Paddocks live behind other windows, so a keyboard shortcut (with the
    /// tray icon and a double-click on the desktop) is how you toggle them.
    /// Returns false when the hotkey is wanted but could not be had.
    /// </summary>
    internal bool ConfigureHotkey()
    {
        var settings = Settings.Settings;

        _hotkeys ??= new HotkeyService();
        _hotkeys.UnregisterAll();
        HotkeyActive = false;

        if (!settings.QuickHideEnabled)
            return true;

        HotkeyActive = _hotkeys.Register(settings.QuickHideHotkey, TogglePaddocks);

        if (!HotkeyActive)
            Log.Warn($"Quick-hide hotkey '{settings.QuickHideHotkey}' could not be registered.");

        return HotkeyActive;
    }

    // --- Tray menu commands ---

    void ITrayCommands.NewPaddock() => CreateNewPaddock();

    void ITrayCommands.TogglePaddocks() => TogglePaddocks();

    bool ITrayCommands.PaddocksHidden => Host is { PaddocksHidden: true };

    string? ITrayCommands.ToggleHotkey => HotkeyActive ? Settings.Settings.QuickHideHotkey : null;

    void ITrayCommands.OpenAutoOrganize() => Views.AutoOrganizeWindow.ShowFor(null);

    void ITrayCommands.RestoreAllIcons() => RestoreAllIcons();

    void ITrayCommands.OpenSettings() => OpenSettings();

    void ITrayCommands.OpenQuickGuide() => Views.WelcomeWindow.ShowGuide(firstRun: false);

    void ITrayCommands.OpenIconsFolder() => OpenInShell(IconStore.StoreRoot);

    void ITrayCommands.OpenDataFolder() => OpenInShell(AppPaths.DataFolder);

    void ITrayCommands.OpenLog() => OpenInShell(AppPaths.LogFile);

    void ITrayCommands.Exit() => ExitApplication();

    private void CreateNewPaddock() => Host?.CreatePaddockInteractive();

    /// <summary>
    /// Applies the Draw on Desktop and Double-click Desktop settings: the
    /// mouse hook runs while either is on.
    /// </summary>
    internal void ConfigureDesktopGestures()
    {
        var settings = Settings.Settings;
        _gestures?.Configure(settings.DrawOnDesktop, settings.DoubleClickToHide);
        _drawController?.SetEnabled(settings.DrawOnDesktop);
    }

    private void TogglePaddocks() => Host?.ToggleQuickHide();

    private void RestoreAllIcons()
    {
        if (Host is null)
            return;

        var held = PaddockManager.GetPaddocks().Sum(p => p.Icons.Count);

        if (held == 0)
        {
            Views.MessageDialog.Inform("Nothing to restore", "Your paddocks are empty: every icon is already on the desktop.");
            return;
        }

        var confirmed = Views.MessageDialog.Confirm(
            held == 1 ? "Put the icon in your paddocks back on the desktop?" : $"Put all {held} icons back on the desktop?",
            "Every paddock is emptied. The paddocks themselves stay where they are.",
            confirm: "Restore");

        if (!confirmed)
            return;

        var restored = Host.RestoreAllIconsToDesktop();
        Log.Info($"Restore All: put {restored} icon(s) back on the desktop.");

        if (restored < held)
        {
            Views.MessageDialog.Inform(
                $"{restored} of {held} icons are back on the desktop",
                "The rest could not be moved — a file may be open in another program. They are still in their paddocks; try again in a moment.");
        }
    }

    internal void OpenSettings() => Views.SettingsWindow.ShowOrActivate();

    /// <summary>
    /// Opens a folder or file with whatever Windows opens it with: Paddock's
    /// icon store (where paddocked icons really are), the folder holding
    /// settings.json, or the log.
    /// </summary>
    private static void OpenInShell(string path)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            Log.Error($"Could not open '{path}'.", ex);
        }
    }

    /// <summary>
    /// Tray → Exit. While Paddock is closed, icons in paddocks are not on the
    /// desktop, so say so and offer to put them back first. (Logging off or
    /// shutting down never asks: the icons simply wait for the next start.)
    /// </summary>
    private void ExitApplication()
    {
        var moved = PaddockManager.CountMovedIcons();

        if (moved > 0)
        {
            switch (Views.ExitPromptWindow.Ask(moved, IconStore.StoreRoot))
            {
                case Views.ExitChoice.Cancel:
                    return;

                case Views.ExitChoice.RestoreToDesktop:
                    var restored = Host?.RestoreAllIconsToDesktop() ?? 0;
                    Log.Info($"Exit: put {restored} icon(s) back on the desktop first.");
                    break;

                default:
                    Log.Info($"Exit: {moved} icon(s) wait in their paddocks.");
                    break;
            }
        }

        PaddockManager.SaveLayout();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // First of all: whatever happens on the way out, this is not a crash.
        _supervision?.ExitingOnPurpose();

        PaddockManager?.SaveLayout();

        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _activateWait?.Unregister(null);
        _activateEvent?.Dispose();

        _hotkeys?.Dispose();
        _gestures?.Dispose();
        _drawController?.Dispose();
        AutoOrganize?.Dispose();
        Host?.Dispose();
        ShellHookService?.Dispose();
        DesktopIconService?.Dispose();
        IconExtractor?.Dispose();

        if (_instanceMutex is not null)
        {
            _instanceMutex.ReleaseMutex();
            _instanceMutex.Dispose();
            _instanceMutex = null;
        }

        Log.Info("Paddock exited.");
        _supervision?.Dispose();

        _tray?.Dispose();

        base.OnExit(e);
    }
}
