using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using Paddock.App.Helpers;
using Paddock.App.ViewModels;
using Paddock.App.Views;
using Paddock.Core.Models;
using Paddock.Core.Services;

namespace Paddock.App.Services;

/// <summary>
/// Owns the live paddock windows: creates them from the saved layout, keeps them
/// pinned at desktop level, and keeps them in step with what is on disk.
/// </summary>
internal sealed class PaddockHost : IDisposable
{
    /// <summary>
    /// How often the desktop-level z-order is re-asserted. WM_WINDOWPOSCHANGING
    /// covers our own windows, but this also recovers if Explorer restarts (the
    /// desktop window we anchor to gets a new handle) or another app reshuffles
    /// the z-order behind our back.
    /// </summary>
    private static readonly TimeSpan ZOrderInterval = TimeSpan.FromSeconds(3);

    /// <summary>
    /// How often paddocks are re-synced with their folders regardless of
    /// file-watcher events, which can be lost when many changes land at once.
    /// </summary>
    private static readonly TimeSpan ResyncInterval = TimeSpan.FromMinutes(1);

    private readonly App _app;
    private readonly List<PaddockWindow> _windows = new();
    private readonly DispatcherTimer _zOrderTimer;
    private readonly DispatcherTimer _resyncTimer;

    /// <summary>
    /// A second re-pin shortly after a foreground change. Show Desktop moves
    /// the icon view into a different window on some Windows versions, and that
    /// can land just after the foreground notification does.
    /// </summary>
    private readonly DispatcherTimer _settleTimer;

    private bool _paddocksHidden;
    private bool _disposed;

    /// <summary>Quick Hide hid the desktop's own icons, and must show them again.</summary>
    private bool _hidDesktopIcons;

    /// <summary>Keeps trying to show the desktop icons again if Explorer would not the first time.</summary>
    private readonly DispatcherTimer _iconRetryTimer;

    internal PaddockHost(App app)
    {
        _app = app;

        _zOrderTimer = new DispatcherTimer { Interval = ZOrderInterval };
        _zOrderTimer.Tick += (_, _) => PinAllToDesktop();

        _resyncTimer = new DispatcherTimer { Interval = ResyncInterval };
        _resyncTimer.Tick += (_, _) =>
        {
            _app.DesktopIconService.EnsureStoreWatched();
            RefreshFromDisk();
        };

        _iconRetryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _iconRetryTimer.Tick += (_, _) =>
        {
            if (!_paddocksHidden)
                RestoreDesktopIcons();
        };

        _settleTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _settleTimer.Tick += (_, _) =>
        {
            _settleTimer.Stop();
            PinAllToDesktop();
        };
    }

    internal int PaddockCount => _windows.Count;

    /// <summary>Quick Hide is on: paddocks (bar those marked to stay) are off screen.</summary>
    internal bool PaddocksHidden => _paddocksHidden;

    /// <summary>Restores the saved layout and starts watching the environment.</summary>
    internal void Start()
    {
        // A previous run hid the desktop's icons and never got to show them again.
        if (_app.Settings.Settings.DesktopIconsHiddenByPaddock)
        {
            Log.Info("The desktop icons were left hidden by an earlier run; showing them again.");
            RestoreDesktopIcons();
        }

        _app.PaddockManager.ReconcilePaddocks();
        var recovered = RecoverLostIcons();
        ClampAllToMonitors();

        foreach (var model in _app.PaddockManager.GetPaddocks().ToList())
        {
            CreateWindow(model);
        }

        UpdateZOrderTimer();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        _app.ShellHookService.ForegroundChanged += OnForegroundChanged;
        _app.ShellHookService.StartForegroundTracking();
        _app.DesktopIconService.WatchStore(OnStoreChanged);
        _resyncTimer.Start();

        LogStartupState();

        if (recovered.Rebuilt > 0)
        {
            _app.Notify(
                "Paddock rebuilt your paddocks",
                $"Its settings were missing or damaged, so {recovered.Rebuilt} paddock(s) were rebuilt from their folders.");
        }
        else if (recovered.Icons > 0)
        {
            _app.Notify(
                "Paddock found lost icons",
                $"{recovered.Icons} icon(s) had lost their paddock. They are in \"Recovered\" — drag them wherever you like.");
        }
    }

    /// <summary>
    /// Makes sure nothing in the store is out of sight. A paddock folder that
    /// no paddock owns any more (settings.json was unreadable, say) gets its
    /// paddock back: rebuilt from the description kept in the folder, with its
    /// own title, place and look, or else as "Recovered". Items loose at the
    /// top of the store go back on the desktop. Returns how many paddocks were
    /// rebuilt, and how many icons came back into "Recovered" ones.
    /// </summary>
    private (int Rebuilt, int Icons) RecoverLostIcons()
    {
        var manager = _app.PaddockManager;
        var store = _app.IconStore;

        foreach (var stray in store.ListStrayItems())
        {
            if (store.MoveToDesktop(stray) is { } back)
                Log.Info($"'{System.IO.Path.GetFileName(back)}' was loose in the paddock store; put it back on the desktop.");
        }

        var orphans = manager.FindOrphanedFolders();
        if (orphans.Count == 0)
        {
            manager.WriteFolderMetadata();
            return (0, 0);
        }

        var areas = ScreenHelper.GetWorkAreas();
        var primary = areas.FirstOrDefault(a => a.Contains(1, 1));
        if (primary == default)
            primary = areas[0];

        var size = new PaddockModel();
        var gap = Math.Max(12, _app.Settings.Settings.IntelligentSpacing);

        var rebuilt = new List<string>();
        var adopted = new List<string>();

        using (manager.DeferSave())
        {
            // Those that describe themselves first, so the rest fit around them.
            foreach (var id in orphans)
            {
                if (manager.RestoreFromFolder(id) is not null)
                    rebuilt.Add(id);
            }

            var homeless = orphans.Except(rebuilt).ToList();
            for (var i = 0; i < homeless.Count; i++)
            {
                var spot = _app.LayoutEngine.FindFreeSpot(manager.GetPaddocks(), primary, size.Width, size.Height, gap)
                           ?? (primary.Left + gap * (i + 1), primary.Top + gap * (i + 1));
                var title = homeless.Count == 1 ? "Recovered" : $"Recovered {i + 1}";

                manager.AdoptFolder(homeless[i], title, spot.X, spot.Y, size.Width, size.Height);
                adopted.Add(homeless[i]);
            }

            manager.ReconcilePaddocks();
        }

        manager.WriteFolderMetadata();

        var icons = adopted.Sum(id => manager.GetPaddock(id)?.Icons.Count ?? 0);
        Log.Warn($"Found {orphans.Count} paddock folder(s) no paddock owned any more: rebuilt {rebuilt.Count} from " +
                 $"their own description, and put {icons} icon(s) from the rest in \"Recovered\".");
        return (rebuilt.Count, icons);
    }

    /// <summary>
    /// One-time snapshot of what we restored and onto what. Cheap, and the first
    /// thing worth knowing when a layout comes back looking wrong.
    /// </summary>
    private void LogStartupState()
    {
        var monitors = ScreenHelper.GetWorkAreas();
        Log.Info($"{_windows.Count} paddock(s) restored across {monitors.Count} monitor(s) " +
                 $"at {ScreenHelper.DipScale:0.##}x scale. Store: {_app.IconStore.StoreRoot}");

        foreach (var window in _windows)
        {
            var vm = window.ViewModel;
            Log.Info($"  \"{vm.Title}\" at {vm.X:0},{vm.Y:0} {vm.Width:0}x{vm.Height:0} " +
                     $"with {vm.Icons.Count} icon(s).");
        }
    }

    /// <summary>Asks the user to draw an area, then creates a paddock there.</summary>
    internal void CreatePaddockInteractive()
    {
        var area = DrawAreaWindow.PickArea();
        if (area is null)
            return;

        CreatePaddock(area.Value, beginRename: true, collectIconsUnderneath: true);
    }

    /// <summary>
    /// Creates a paddock over a screen area (DIPs). With <paramref name="collectIconsUnderneath"/>
    /// the desktop icons it was drawn over move into it, as with Fences. With
    /// <paramref name="beginRename"/> its title then opens for editing, so a
    /// freshly drawn paddock can be named without a trip to the context menu.
    /// </summary>
    internal PaddockModel CreatePaddock(
        Rect screenArea,
        bool beginRename = false,
        bool collectIconsUnderneath = false,
        string title = "New Paddock")
    {
        var model = _app.PaddockManager.CreatePaddock(
            title: title,
            x: screenArea.X,
            y: screenArea.Y,
            width: screenArea.Width,
            height: screenArea.Height);

        _app.LayoutEngine.ClampToBounds(model, ScreenHelper.GetWorkAreaFor(model));
        _app.PaddockManager.SaveLayout();

        // A new paddock should be visible even if paddocks were hidden.
        if (_paddocksHidden)
            SetPaddocksVisible(true);

        var window = CreateWindow(model);
        window.PinToDesktop();
        UpdateZOrderTimer();

        Log.Info($"Created paddock at {model.X:0},{model.Y:0} {model.Width:0}x{model.Height:0}.");

        if (collectIconsUnderneath)
            CollectIconsUnderneath(window, beginRename);
        else if (beginRename)
            window.ViewModel.BeginRenameTitle();

        return model;
    }

    /// <summary>
    /// Creates a paddock with this title in a free spot on the primary
    /// monitor — for rules that name a paddock the user does not have yet.
    /// </summary>
    internal PaddockModel CreateNamedPaddock(string title)
    {
        var areas = ScreenHelper.GetWorkAreas();
        var primary = areas.FirstOrDefault(a => a.Contains(1, 1));
        if (primary == default)
            primary = areas[0];

        var defaults = new PaddockModel();
        var gap = Math.Max(12, _app.Settings.Settings.IntelligentSpacing);
        var spot = _app.LayoutEngine.FindFreeSpot(_app.PaddockManager.GetPaddocks(), primary, defaults.Width, defaults.Height, gap)
                   ?? (primary.Left + (primary.Width - defaults.Width) / 2, primary.Top + (primary.Height - defaults.Height) / 2);

        return CreatePaddock(new Rect(spot.X, spot.Y, defaults.Width, defaults.Height), title: title);
    }

    /// <summary>
    /// Moves items off the desktop into a paddock for an auto-organize rule,
    /// and briefly outlines the paddock so the user sees where they went.
    /// Returns how many moved.
    /// </summary>
    internal int MoveIntoPaddock(string paddockId, IReadOnlyCollection<string> desktopPaths)
    {
        var added = _app.PaddockManager.MoveDesktopItemsIntoPaddock(paddockId, desktopPaths);
        if (added.Count == 0)
            return 0;

        if (FindWindow(paddockId) is { } window)
        {
            window.ViewModel.RefreshIcons();
            window.ViewModel.HighlightArrival();
        }

        _app.DesktopIconService.NotifyShellOfDesktopChange();
        return added.Count;
    }

    /// <summary>
    /// Moves the desktop icons a new paddock covers into it, then (optionally)
    /// opens its title for naming. Explorer is asked where its icons are on a
    /// background thread; the moves themselves happen here, as one batch — one
    /// settings write, and at most one permission prompt for all-users items.
    /// </summary>
    private async void CollectIconsUnderneath(PaddockWindow window, bool beginRename)
    {
        try
        {
            var spots = await Task.Run(_app.DesktopIconService.GetIconSpots);

            var vm = window.ViewModel;
            var scale = ScreenHelper.DipScale;
            var area = new LayoutBounds(vm.X * scale, vm.Y * scale, vm.Width * scale, vm.Height * scale);
            var items = DesktopLayout.ItemsUnder(spots, area, _app.IconStore);

            if (items.Count > 0 && _windows.Contains(window))
            {
                vm.AddIcons(items);
                _app.DesktopIconService.NotifyShellOfDesktopChange();
            }

            Log.Info($"New paddock collected {items.Count} of the {spots.Count} desktop icon(s) found.");
        }
        catch (Exception ex)
        {
            Log.Error("Could not collect the icons under the new paddock.", ex);
        }

        if (beginRename && _windows.Contains(window))
            window.ViewModel.BeginRenameTitle();
    }

    internal void RemovePaddock(PaddockWindow window)
    {
        _windows.Remove(window);
        var paddockId = window.ViewModel.Id;

        window.Close();

        // Deleting the paddock moves its items back onto the desktop.
        _app.PaddockManager.DeletePaddock(paddockId);
        _app.DesktopIconService.NotifyShellOfDesktopChange();
        UpdateZOrderTimer();
    }

    // --- Visibility ---

    internal void ToggleQuickHide() => SetPaddocksVisible(_paddocksHidden);

    internal void SetPaddocksVisible(bool visible)
    {
        _paddocksHidden = !visible;
        Log.Info(visible ? "Quick Hide: showing paddocks." : "Quick Hide: hiding paddocks.");

        foreach (var window in _windows)
        {
            if (!visible && window.ViewModel.ExcludeFromQuickHide)
                continue;

            if (visible)
            {
                window.Show();
                window.PinToDesktop();
            }
            else
            {
                window.Hide();
            }
        }

        if (visible)
            RestoreDesktopIcons();
        else
            HideDesktopIcons();

        UpdateZOrderTimer();
    }

    /// <summary>
    /// Quick Hide takes the desktop's own icons with it, as Fences does —
    /// unless that is turned off, or the user already hid them themselves (in
    /// which case they are theirs to show again, not ours).
    /// </summary>
    private void HideDesktopIcons()
    {
        var settings = _app.Settings.Settings;
        if (!settings.QuickHideDesktopIcons || _hidDesktopIcons)
            return;

        if (_app.DesktopIconService.AreDesktopIconsShown() != true)
            return;

        // Noted before asking: if Explorer is slow, it may still hide them
        // after the request has timed out, and then Paddock must know to show
        // them again. Showing icons that are already showing does nothing.
        _hidDesktopIcons = true;
        settings.DesktopIconsHiddenByPaddock = true;
        _app.Settings.Save();

        _app.DesktopIconService.SetDesktopIconsShown(false);
    }

    /// <summary>Shows the desktop's icons again if Paddock hid them (now, or in an earlier run).</summary>
    internal void RestoreDesktopIcons()
    {
        var settings = _app.Settings.Settings;
        if (!_hidDesktopIcons && !settings.DesktopIconsHiddenByPaddock)
            return;

        if (!_app.DesktopIconService.SetDesktopIconsShown(true))
        {
            // Explorer not ready (just after logon, say) or not answering: keep
            // the note, and keep trying while Paddock runs.
            if (!_disposed && !_iconRetryTimer.IsEnabled)
                _iconRetryTimer.Start();

            return;
        }

        _iconRetryTimer.Stop();
        _hidDesktopIcons = false;
        settings.DesktopIconsHiddenByPaddock = false;
        _app.Settings.Save();
    }

    /// <summary>
    /// The re-pin timer only earns its keep while something is on screen; with
    /// every paddock hidden it would just be waking the UI thread.
    /// </summary>
    private void UpdateZOrderTimer()
    {
        var needed = _windows.Any(w => w.IsVisible);

        if (needed && !_zOrderTimer.IsEnabled)
            _zOrderTimer.Start();
        else if (!needed && _zOrderTimer.IsEnabled)
            _zOrderTimer.Stop();
    }

    // --- Contents ---

    /// <summary>
    /// Moves every item in every paddock back to the desktop. The escape hatch:
    /// after this, nothing of the user's is left inside Paddock's folders.
    /// </summary>
    internal int RestoreAllIconsToDesktop()
    {
        var manager = _app.PaddockManager;
        var restored = 0;

        using (manager.DeferSave())
        {
            foreach (var paddock in manager.GetPaddocks().ToList())
            {
                foreach (var icon in paddock.Icons.ToList())
                {
                    if (manager.EjectIcon(paddock.Id, icon.DesktopPath) is not null)
                        restored++;
                }
            }
        }

        RefreshAll();
        _app.DesktopIconService.NotifyShellOfDesktopChange();
        return restored;
    }

    internal void RefreshAll()
    {
        foreach (var window in _windows)
        {
            window.ViewModel.RefreshIcons();
        }
    }

    internal void RefreshPaddock(string paddockId)
        => FindWindow(paddockId)?.ViewModel.RefreshIcons();

    /// <summary>
    /// Re-syncs every paddock with its folder, redrawing only if something
    /// actually changed — the store watcher also fires for our own moves, and
    /// rebuilding the icon lists needlessly would reset scroll positions.
    /// </summary>
    internal void RefreshFromDisk()
    {
        if (_app.PaddockManager.ReconcilePaddocks())
            RefreshAll();
    }

    // --- Lookup ---

    internal PaddockWindow? FindWindow(string paddockId)
        => _windows.FirstOrDefault(w => w.ViewModel.Id == paddockId);

    /// <summary>The visible paddock under a screen point (DIPs), if any.</summary>
    internal PaddockWindow? FindWindowAt(Point screenPoint)
        => _windows.FirstOrDefault(w => w.IsVisible && w.ScreenBounds.Contains(screenPoint));

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _zOrderTimer.Stop();
        _settleTimer.Stop();
        _resyncTimer.Stop();

        // Never leave the user's desktop empty behind us.
        _iconRetryTimer.Stop();
        RestoreDesktopIcons();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _app.ShellHookService.ForegroundChanged -= OnForegroundChanged;

        foreach (var window in _windows.ToList())
        {
            window.Close();
        }

        _windows.Clear();
    }

    private PaddockWindow CreateWindow(PaddockModel model)
    {
        var viewModel = new PaddockViewModel(model, _app.PaddockManager);
        var window = new PaddockWindow(viewModel, _app.ShellHookService);

        viewModel.RemoveRequested += () => RemovePaddock(window);

        _windows.Add(window);

        if (!_paddocksHidden || viewModel.ExcludeFromQuickHide)
            window.Show();

        return window;
    }

    private void PinAllToDesktop()
    {
        foreach (var window in _windows)
        {
            if (window.IsVisible)
                window.PinToDesktop();
        }
    }

    /// <summary>
    /// Keeps every paddock fully on a monitor — the layout is saved in screen
    /// coordinates, so a resolution change or an unplugged display could
    /// otherwise leave one parked off-screen.
    /// </summary>
    private void ClampAllToMonitors()
    {
        var models = _app.PaddockManager.GetPaddocks();
        if (models.Count == 0)
            return;

        var moved = false;

        foreach (var model in models)
        {
            var before = (model.X, model.Y, model.Width, model.Height);
            _app.LayoutEngine.ClampToBounds(model, ScreenHelper.GetWorkAreaFor(model));

            if (before != (model.X, model.Y, model.Width, model.Height))
                moved = true;
        }

        if (moved)
            _app.PaddockManager.SaveLayout();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        _app.Dispatcher.InvokeAsync(() =>
        {
            ScreenHelper.Invalidate();
            ClampAllToMonitors();

            foreach (var window in _windows)
            {
                window.ApplyModelBounds();
            }

            PinAllToDesktop();
        });
    }

    /// <summary>
    /// Win+D raises the desktop above every application. Following it straight
    /// away keeps paddocks — and the icons inside them — on screen when the user
    /// has just asked to see their desktop.
    /// </summary>
    private void OnForegroundChanged()
    {
        if (_disposed)
            return;

        PinAllToDesktop();
        _settleTimer.Stop();
        _settleTimer.Start();
    }

    private void OnStoreChanged()
    {
        // Raised on a watcher thread — hop to the UI before touching windows.
        _app.Dispatcher.InvokeAsync(RefreshFromDisk);
    }
}
