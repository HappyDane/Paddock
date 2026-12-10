using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Paddock.App.Helpers;
using Paddock.App.ViewModels;
using Paddock.Core.Models;
using Paddock.Core.Services;
using Paddock.Shell;

namespace Paddock.App.Views;

/// <summary>
/// The visible paddock: title strip, icon grid, and all of the mouse and
/// keyboard handling for moving, resizing and filling it. Geometry changes are
/// applied to the hosting <see cref="PaddockWindow"/>, since each paddock is
/// its own window.
/// </summary>
public partial class PaddockControl : UserControl
{
    /// <summary>Opening more than this many items at once is almost always a slip.</summary>
    private const int MaxLaunchAtOnce = 15;

    private static readonly Duration FadeIn = new(TimeSpan.FromMilliseconds(150));
    private static readonly Duration FadeOut = new(TimeSpan.FromMilliseconds(250));

    private System.ComponentModel.PropertyChangedEventHandler? _vmPropertyChangedHandler;

    // Window-drag state
    private bool _isDraggingWindow;
    private Point _dragGrabOffset;
    private Point _dragTarget;

    // Edge-resize state: which edges, from where, and where it has got to.
    private ResizeEdges _resizeEdges;
    private Point _resizeStartCursor;
    private LayoutBounds _resizeStart;
    private LayoutBounds _resizeCurrent;
    private List<LayoutBounds> _resizeNeighbours = [];

    // Icon-drag state
    private Point _iconDragStart;
    private bool _iconDragStarted;
    private IconViewModel? _pressedIcon;

    /// <summary>
    /// A press on an icon that is part of a larger selection: the selection
    /// narrows to that icon only if the press turns out to be a click, not the
    /// start of dragging them all.
    /// </summary>
    private IconViewModel? _narrowOnRelease;

    /// <summary>A drag is over the paddock, so the outline must stay up whatever a pulse does.</summary>
    private bool _dragOver;

    /// <summary>The paddock looks "in use": chrome showing, a hover title visible.</summary>
    private bool _engaged;

    /// <summary>
    /// The user just rolled the paddock up with the pointer still on it: do
    /// not pop it straight back open until the pointer has been away.
    /// </summary>
    private bool _peekSuppressed;

    private readonly DispatcherTimer _peekTimer;
    private readonly DispatcherTimer _unpeekTimer;

    private Action? _arrivalHandler;

    public PaddockControl()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;

        // A rolled-up paddock opens after the pointer has rested on it a
        // moment (passing over it should not), and closes a moment after the
        // pointer leaves (overshooting the edge should not).
        _peekTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _peekTimer.Tick += (_, _) =>
        {
            _peekTimer.Stop();
            if (IsEngaged && CanPeek)
                ViewModel.IsPeeking = true;
        };

        _unpeekTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _unpeekTimer.Tick += (_, _) =>
        {
            _unpeekTimer.Stop();
            if (!IsEngaged && DataContext is PaddockViewModel vm)
                vm.IsPeeking = false;
        };

        Unloaded += (_, _) =>
        {
            _peekTimer.Stop();
            _unpeekTimer.Stop();
        };
    }

    private PaddockViewModel ViewModel => (PaddockViewModel)DataContext;

    private PaddockWindow? HostWindow => Window.GetWindow(this) as PaddockWindow;

    private static App CurrentApp => (App)Application.Current;

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is PaddockViewModel oldVm && _vmPropertyChangedHandler is not null)
            oldVm.PropertyChanged -= _vmPropertyChangedHandler;

        if (e.OldValue is PaddockViewModel previous && _arrivalHandler is not null)
            previous.ArrivalHighlightRequested -= _arrivalHandler;

        if (e.NewValue is PaddockViewModel vm)
        {
            _arrivalHandler = () => Dispatcher.BeginInvoke(PulseArrival);
            vm.ArrivalHighlightRequested += _arrivalHandler;

            UpdateTitle(animate: false);
            _vmPropertyChangedHandler = (_, args) =>
            {
                switch (args.PropertyName)
                {
                    case nameof(PaddockViewModel.IsRenaming):
                        UpdateRenameState(vm.IsRenaming);
                        break;

                    case nameof(PaddockViewModel.TitleVisibility):
                    case nameof(PaddockViewModel.IsRolledUp):
                        UpdateTitle(animate: true);
                        break;
                }
            };
            vm.PropertyChanged += _vmPropertyChangedHandler;
        }
    }

    // --- Engagement: hover chrome, hover titles, and peeking into a rolled-up paddock ---

    /// <summary>
    /// The pointer is on the paddock, or something that belongs to it is in
    /// use: its menu, its Appearance panel, a rename, a drag over it, a move
    /// or a resize. (The menu and the panel are windows of their own, so the
    /// pointer "leaves" the paddock to reach them.)
    /// </summary>
    private bool IsEngaged
        => IsMouseOver
           || _dragOver
           || _isDraggingWindow
           || _resizeEdges != ResizeEdges.None
           || AppearancePopup.IsOpen
           || ContextMenu is { IsOpen: true }
           || (DataContext is PaddockViewModel { IsRenaming: true });

    private bool CanPeek
        => DataContext is PaddockViewModel { IsRolledUp: true }
           && !_peekSuppressed
           && string.Equals(CurrentApp.Settings.Settings.RollUpExpandMode, "hover", StringComparison.OrdinalIgnoreCase);

    /// <summary>Brings the chrome, the title and the peek state in line with <see cref="IsEngaged"/>.</summary>
    private void UpdateEngagement()
    {
        if (DataContext is not PaddockViewModel vm)
            return;

        var engaged = IsEngaged;

        if (engaged != _engaged)
        {
            _engaged = engaged;
            Fade(HoverChrome, engaged ? 1 : 0, engaged);
            Fade(LockGlyph, engaged ? 0.9 : 0, engaged);
            UpdateTitle(animate: true);
        }

        if (engaged)
        {
            _unpeekTimer.Stop();

            if (CanPeek && !vm.IsPeeking && !_peekTimer.IsEnabled)
                _peekTimer.Start();
        }
        else
        {
            _peekTimer.Stop();
            _peekSuppressed = false;

            if (vm.IsPeeking && !_unpeekTimer.IsEnabled)
                _unpeekTimer.Start();
        }
    }

    private static void Fade(UIElement element, double to, bool showing)
        => element.BeginAnimation(OpacityProperty, new DoubleAnimation(to, showing ? FadeIn : FadeOut));

    private void Paddock_MouseEnter(object sender, MouseEventArgs e) => UpdateEngagement();

    private void Paddock_MouseLeave(object sender, MouseEventArgs e) => UpdateEngagement();

    private void ContextMenu_OpenedOrClosed(object sender, RoutedEventArgs e) => UpdateEngagement();

    private void AppearancePopup_OpenedOrClosed(object? sender, EventArgs e) => UpdateEngagement();

    // --- Title ---

    /// <summary>
    /// Shows the title as its mode asks: always, never, or — on hover — only
    /// while the paddock is in use. A rolled-up paddock is nothing but its
    /// title, so there a hover title stays visible.
    /// </summary>
    private void UpdateTitle(bool animate)
    {
        if (DataContext is not PaddockViewModel vm || vm.IsRenaming)
            return;

        var mode = vm.TitleVisibility;

        TitleText.Visibility = mode == TitleVisibility.Hidden
            ? Visibility.Collapsed
            : Visibility.Visible;

        var visible = mode != TitleVisibility.Hover || _engaged || vm.IsRolledUp;
        var opacity = visible ? 1.0 : 0.0;

        if (animate)
        {
            Fade(TitleText, opacity, visible);
        }
        else
        {
            TitleText.BeginAnimation(OpacityProperty, null);
            TitleText.Opacity = opacity;
        }
    }

    private void UpdateRenameState(bool isRenaming)
    {
        if (isRenaming)
        {
            TitleText.Visibility = Visibility.Collapsed;
            LockGlyph.Visibility = Visibility.Collapsed;
            RenameBox.Visibility = Visibility.Visible;

            // Deferred: when rename is started from the context menu, the menu is
            // still closing and would take focus straight back off the text box.
            Dispatcher.InvokeAsync(
                () =>
                {
                    // The window has to be active for the box to take keystrokes.
                    // If Windows will not hand Paddock the foreground, leave the
                    // title as it is rather than show a box nobody can type in.
                    if (HostWindow?.Activate() == false)
                    {
                        ViewModel.CancelRename();
                        return;
                    }

                    RenameBox.Focus();
                    Keyboard.Focus(RenameBox);
                    RenameBox.SelectAll();
                },
                DispatcherPriority.Input);
        }
        else
        {
            RenameBox.Visibility = Visibility.Collapsed;
            LockGlyph.ClearValue(VisibilityProperty);
            LockGlyph.SetBinding(VisibilityProperty, nameof(PaddockViewModel.LockGlyphVisibility));
            UpdateTitle(animate: false);

            // Keys go back to the paddock (arrows, Enter) rather than nowhere.
            if (IsKeyboardFocusWithin)
                Focus();
        }

        UpdateEngagement();
    }

    // --- Moving the paddock ---

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        Focus();

        if (e.ClickCount == 2)
        {
            ToggleRollUp();
            e.Handled = true;
            return;
        }

        if (ViewModel.IsRenaming)
            return;

        // The press is still the paddock's own (not a click-through to
        // "clear the selection" below), even when it will not move.
        e.Handled = true;

        if (ViewModel.IsLocked)
            return;

        var window = HostWindow;
        if (window is null)
            return;

        var cursor = ScreenHelper.GetCursorPosition();
        _dragGrabOffset = new Point(cursor.X - window.Left, cursor.Y - window.Top);
        _dragTarget = new Point(window.Left, window.Top);
        _isDraggingWindow = true;
        TitleArea.CaptureMouse();
    }

    private void TitleBar_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDraggingWindow)
            return;

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndWindowDrag();
            return;
        }

        var window = HostWindow;
        if (window is null)
            return;

        var cursor = ScreenHelper.GetCursorPosition();
        var targetX = cursor.X - _dragGrabOffset.X;
        var targetY = cursor.Y - _dragGrabOffset.Y;

        var settings = CurrentApp.Settings.Settings;
        if (settings.SnapEnabled && !IsAltDown)
        {
            // Snap against the monitor the paddock is being dragged onto.
            var bounds = ScreenHelper.GetWorkAreaFor(targetX, targetY, ViewModel.Width, ViewModel.DisplayHeight);
            var snapped = ViewModel.SnapPosition(
                targetX,
                targetY,
                CurrentApp.LayoutEngine,
                CurrentApp.PaddockManager.GetPaddocks(),
                bounds,
                settings.IntelligentSpacing);

            targetX = snapped.X;
            targetY = snapped.Y;
        }

        _dragTarget = new Point(targetX, targetY);
        window.SetScreenBounds(targetX, targetY, window.Width, window.Height);
    }

    private void TitleBar_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isDraggingWindow)
            EndWindowDrag();
    }

    private void TitleBar_LostMouseCapture(object sender, MouseEventArgs e)
    {
        // Capture can be taken away (Alt+Tab, a system dialog) without a
        // button-up ever arriving; the move still has to be finished.
        if (_isDraggingWindow)
            EndWindowDrag();
    }

    private void EndWindowDrag()
    {
        if (!_isDraggingWindow)
            return;

        _isDraggingWindow = false;
        TitleArea.ReleaseMouseCapture();

        ViewModel.UpdatePosition(_dragTarget.X, _dragTarget.Y);
        UpdateEngagement();
    }

    /// <summary>Holding Alt while moving or resizing turns snapping off for that drag.</summary>
    private static bool IsAltDown => (Keyboard.Modifiers & ModifierKeys.Alt) != 0;

    private void ToggleRollUp()
    {
        var wasOpen = ViewModel.IsExpanded;
        ViewModel.ToggleRollUp();

        // Rolled up by hand with the pointer on it: stay rolled up.
        if (wasOpen && ViewModel.IsRolledUp)
            _peekSuppressed = true;

        UpdateEngagement();
    }

    // --- Resizing ---

    private void ResizeHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag } handle
            || !Enum.TryParse<ResizeEdges>(tag, out var edges)
            || ViewModel.IsLocked
            || HostWindow is not { } window)
        {
            return;
        }

        e.Handled = true;

        _resizeEdges = edges;
        _resizeStartCursor = ScreenHelper.GetCursorPosition();
        _resizeStart = new LayoutBounds(window.Left, window.Top, window.Width, window.Height);
        _resizeCurrent = _resizeStart;

        var id = ViewModel.Id;
        _resizeNeighbours = CurrentApp.PaddockManager.GetPaddocks()
            .Where(p => p.Id != id)
            .Select(p => new LayoutBounds(p.X, p.Y, p.Width, p.IsRolledUp ? PaddockViewModel.TitleBarHeight : p.Height))
            .ToList();

        handle.CaptureMouse();
    }

    private void ResizeHandle_MouseMove(object sender, MouseEventArgs e)
    {
        if (_resizeEdges == ResizeEdges.None || HostWindow is not { } window)
            return;

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndResize(sender);
            return;
        }

        var cursor = ScreenHelper.GetCursorPosition();
        var settings = CurrentApp.Settings.Settings;
        var bounds = ScreenHelper.GetWorkAreaFor(_resizeStart.Left, _resizeStart.Top, _resizeStart.Width, _resizeStart.Height);

        var next = CurrentApp.LayoutEngine.Resize(
            _resizeStart,
            _resizeEdges,
            cursor.X - _resizeStartCursor.X,
            cursor.Y - _resizeStartCursor.Y,
            bounds,
            _resizeNeighbours,
            settings.IntelligentSpacing,
            snap: settings.SnapEnabled && !IsAltDown,
            minWidth: window.MinWidth,
            minHeight: window.MinHeight);

        if (next == _resizeCurrent)
            return;

        _resizeCurrent = next;
        window.SetScreenBounds(next.Left, next.Top, next.Width, next.Height);
    }

    private void ResizeHandle_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_resizeEdges == ResizeEdges.None)
            return;

        EndResize(sender);
        e.Handled = true;
    }

    private void ResizeHandle_LostMouseCapture(object sender, MouseEventArgs e) => EndResize(sender);

    private void EndResize(object handle)
    {
        if (_resizeEdges == ResizeEdges.None)
            return;

        _resizeEdges = ResizeEdges.None;
        (handle as UIElement)?.ReleaseMouseCapture();

        // A rolled-up paddock was only made wider or narrower: the height it
        // opens to is untouched.
        var height = ViewModel.IsExpanded ? _resizeCurrent.Height : ViewModel.Height;
        ViewModel.UpdateBounds(_resizeCurrent.Left, _resizeCurrent.Top, _resizeCurrent.Width, height);
        UpdateEngagement();
    }

    // --- Rename ---

    private void RenameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ViewModel.CommitRename();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            ViewModel.CancelRename();
            e.Handled = true;
        }
    }

    private void RenameBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsRenaming)
            ViewModel.CommitRename();
    }

    // --- Dropping items in ---

    private void Paddock_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = CanAccept(e) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void Paddock_DragEnter(object sender, DragEventArgs e)
    {
        if (!CanAccept(e))
            return;

        _dragOver = true;
        DropHighlight.BeginAnimation(OpacityProperty, null);
        DropHighlight.Visibility = Visibility.Visible;
        UpdateEngagement();
    }

    private void Paddock_DragLeave(object sender, DragEventArgs e)
    {
        _dragOver = false;
        DropHighlight.Visibility = Visibility.Collapsed;
        UpdateEngagement();
    }

    /// <summary>
    /// Items arrived by themselves (an auto-organize rule): outline the
    /// paddock for a moment and let it fade, so the user sees where they went.
    /// </summary>
    private void PulseArrival()
    {
        if (_dragOver)
            return;

        var fade = new DoubleAnimation(1, 0, new Duration(TimeSpan.FromMilliseconds(1200)))
        {
            BeginTime = TimeSpan.FromMilliseconds(500),
        };

        fade.Completed += (_, _) =>
        {
            if (_dragOver)
                return;

            DropHighlight.BeginAnimation(OpacityProperty, null);
            DropHighlight.Visibility = Visibility.Collapsed;
        };

        DropHighlight.Visibility = Visibility.Visible;
        DropHighlight.BeginAnimation(OpacityProperty, fade);
    }

    private static bool CanAccept(DragEventArgs e)
        => e.Data.GetDataPresent(typeof(IconDragData))
           || e.Data.GetDataPresent(DataFormats.FileDrop);

    private void Paddock_Drop(object sender, DragEventArgs e)
    {
        _dragOver = false;
        DropHighlight.Visibility = Visibility.Collapsed;
        UpdateEngagement();

        // Read the drop now, act on it once the drag has finished. The drag
        // source (Explorer, for a desktop icon) is blocked until this handler
        // returns, and moving files — perhaps after a permission prompt — is
        // better done once it has been let go.
        var request = ViewModel.ReadDrop(e.Data);

        // We move the files ourselves, so tell the drag source there is nothing
        // left for it to do. Reporting Move here would invite Explorer to
        // delete a source path we are about to empty.
        e.Effects = DragDropEffects.None;
        e.Handled = true;

        if (request is null)
            return;

        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            var sourcePaddockId = ViewModel.ApplyDrop(request);

            if (sourcePaddockId is not null)
                CurrentApp.Host?.RefreshPaddock(sourcePaddockId);

            CurrentApp.DesktopIconService.NotifyShellOfDesktopChange();
        });
    }

    // --- Icons: selecting, opening, dragging ---

    /// <summary>A press on the paddock itself, not on an icon: nothing is selected any more.</summary>
    private void Paddock_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        Focus();
        ViewModel.ClearSelection();
    }

    private void Icon_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: IconViewModel icon } element)
            return;

        // Handled, so the paddock's own handler does not clear the selection.
        e.Handled = true;
        Focus();

        _narrowOnRelease = null;
        _iconDragStarted = false;

        // A cell has no MouseDoubleClick event, so detect it via ClickCount.
        if (e.ClickCount == 2)
        {
            _pressedIcon = null;
            ViewModel.ClickIcon(icon);
            icon.Launch();
            return;
        }

        var modifiers = Keyboard.Modifiers;
        var ctrl = (modifiers & ModifierKeys.Control) != 0;
        var shift = (modifiers & ModifierKeys.Shift) != 0;

        if (!ctrl && !shift && icon.IsSelected && ViewModel.SelectedCount > 1)
            _narrowOnRelease = icon;
        else
            ViewModel.ClickIcon(icon, ctrl, shift);

        _pressedIcon = icon;
        _iconDragStart = e.GetPosition(element);
    }

    private void Icon_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: IconViewModel icon }
            && ReferenceEquals(icon, _narrowOnRelease)
            && !_iconDragStarted)
        {
            ViewModel.ClickIcon(icon);
        }

        _narrowOnRelease = null;
        _pressedIcon = null;
    }

    private void Icon_MouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            _iconDragStarted = false;
            _pressedIcon = null;
            return;
        }

        if (_iconDragStarted)
            return;

        // Only the icon the button went down on starts a drag; sliding onto a
        // neighbour with the button held does not pick that one up instead.
        if (sender is not FrameworkElement { DataContext: IconViewModel icon } element
            || !ReferenceEquals(icon, _pressedIcon))
        {
            return;
        }

        // Require a little movement first, so double-click-to-launch still works.
        var delta = e.GetPosition(element) - _iconDragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _iconDragStarted = true;
        _narrowOnRelease = null;

        // Ctrl+click may just have taken this icon out of the selection:
        // dragging it then drags it alone.
        if (!icon.IsSelected)
            ViewModel.ClickIcon(icon);

        var dragged = ViewModel.SelectedIcons;
        var paths = dragged.Select(i => i.FullPath).ToArray();

        var data = new DataObject();
        data.SetData(typeof(IconDragData), new IconDragData
        {
            SourcePaddockId = ViewModel.Id,
            DesktopPaths = paths,
        });

        // Also offer the plain files, so they can be dropped onto the
        // desktop, into a folder, or into any application that accepts files.
        data.SetData(DataFormats.FileDrop, paths);

        // Only items Paddock moved in may be moved out again. A referenced item
        // lives in the user's own folder somewhere; dragging it out must never
        // relocate that file, so drop targets are only offered a copy or link.
        var allowed = dragged.All(i => i.IsManaged)
            ? DragDropEffects.Move | DragDropEffects.Copy | DragDropEffects.Link
            : DragDropEffects.Copy | DragDropEffects.Link;

        DragDropEffects result;

        // Whatever this drops on the desktop — moved, copied or a new shortcut
        // — is where the user wants it: no auto-organize rule may send it back.
        using (CurrentApp.AutoOrganize?.ExpectItemsFromPaddock())
            result = DragDrop.DoDragDrop(element, data, allowed);

        _iconDragStarted = false;
        _pressedIcon = null;
        HandleIconDragFinished(result);
    }

    /// <summary>
    /// After an icon drag ends, whoever accepted the drop has done the work:
    /// another paddock moves the item itself, and Explorer — the desktop, or a
    /// folder window — moves or copies the file. Paddock must not move it as
    /// well: Explorer finishes its move in the background, so a second move
    /// here would race it for the same file (and an icon dropped into, say, an
    /// e-mail would wrongly be thrown out of the paddock). The store watcher
    /// sees the file leave and updates the paddock; refreshing now just makes
    /// that immediate when the move was quick.
    /// </summary>
    private static void HandleIconDragFinished(DragDropEffects result)
    {
        if (result == DragDropEffects.None)
            return;

        CurrentApp.Host?.RefreshFromDisk();
        CurrentApp.DesktopIconService.NotifyShellOfDesktopChange();
    }

    private void Icon_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: IconViewModel icon } element)
            return;

        // Handled here so the paddock's own context menu does not also open.
        e.Handled = true;

        // The menu is for this icon; show that it is the one meant.
        if (!icon.IsSelected || ViewModel.SelectedCount > 1)
            ViewModel.ClickIcon(icon);

        var window = Window.GetWindow(this);
        var handle = window is null ? IntPtr.Zero : new WindowInteropHelper(window).Handle;
        var screenPoint = element.PointToScreen(e.GetPosition(element));

        ShellContextMenu.Show(icon.FullPath, handle, (int)screenPoint.X, (int)screenPoint.Y);

        // The menu may have deleted or renamed the item.
        CurrentApp.Host?.RefreshFromDisk();
    }

    // --- Keyboard ---

    /// <summary>
    /// The keys the desktop itself answers to: arrows walk the icons, Enter
    /// opens what is selected, Ctrl+A selects everything, Esc lets go, and F2
    /// renames the paddock.
    /// </summary>
    private void Paddock_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Typing a name is the text box's business.
        if (ViewModel.IsRenaming || e.OriginalSource is TextBox)
            return;

        // The Appearance panel handles its own keys.
        if (AppearancePopup.IsOpen)
            return;

        var modifiers = Keyboard.Modifiers;
        var shift = (modifiers & ModifierKeys.Shift) != 0;
        var ctrl = (modifiers & ModifierKeys.Control) != 0;

        switch (e.Key)
        {
            case Key.F2:
                ViewModel.BeginRenameTitle();
                break;

            case Key.Enter:
                LaunchSelection();
                break;

            case Key.A when ctrl:
                if (ViewModel.IsExpanded)
                    ViewModel.SelectAllIcons();
                break;

            case Key.Escape:
                ViewModel.ClearSelection();
                break;

            case Key.Left:
                MoveSelection(SelectionMove.Left, shift);
                break;

            case Key.Right:
                MoveSelection(SelectionMove.Right, shift);
                break;

            case Key.Up:
                MoveSelection(SelectionMove.Up, shift);
                break;

            case Key.Down:
                MoveSelection(SelectionMove.Down, shift);
                break;

            case Key.Home:
                MoveSelection(SelectionMove.First, shift);
                break;

            case Key.End:
                MoveSelection(SelectionMove.Last, shift);
                break;

            default:
                return;
        }

        e.Handled = true;
    }

    private void MoveSelection(SelectionMove move, bool extend)
    {
        if (!ViewModel.IsExpanded)
            return;

        // How many icons fit across decides what "up" and "down" mean.
        var cell = ViewModel.IconCellWidth + 4;
        var columns = Math.Max(1, (int)(IconList.ActualWidth / cell));

        if (ViewModel.MoveSelection(move, columns, extend) is { } focused
            && IconList.ItemContainerGenerator.ContainerFromItem(focused) is FrameworkElement container)
        {
            container.BringIntoView();
        }
    }

    private void LaunchSelection()
    {
        foreach (var icon in ViewModel.SelectedIcons.Take(MaxLaunchAtOnce))
            icon.Launch();
    }

    // --- Context menu ---

    private void ContextMenu_Rename(object sender, RoutedEventArgs e)
    {
        ViewModel.BeginRenameTitle();
    }

    /// <summary>
    /// Opens the Appearance popover once the menu has closed; opening it while
    /// the menu still holds the mouse would close it again straight away.
    /// </summary>
    private void ContextMenu_Appearance(object sender, RoutedEventArgs e)
        => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => AppearancePopup.IsOpen = true);

    private void ContextMenu_AutoOrganize(object sender, RoutedEventArgs e)
        => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => AutoOrganizeWindow.ShowFor(ViewModel.Id));

    private void ContextMenu_Remove(object sender, RoutedEventArgs e)
    {
        ViewModel.Remove();
    }

    private void ContextMenu_ToggleRollUp(object sender, RoutedEventArgs e) => ToggleRollUp();

    /// <summary>
    /// Moves a whole category of desktop items into this paddock. The category
    /// comes from the menu item's Tag, and the count is always confirmed first —
    /// this moves real files.
    /// </summary>
    private void ContextMenu_FillFromDesktop(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag }
            || !Enum.TryParse<DesktopItemCategory>(tag, out var category))
        {
            return;
        }

        var items = DesktopItemFilter.Filter(CurrentApp.DesktopIconService.GetDesktopItems(), category);
        var description = DesktopItemFilter.Describe(category);

        if (items.Count == 0)
        {
            MessageDialog.Inform(
                "Nothing to collect",
                $"There are no {description} on the desktop.");
            return;
        }

        var confirmed = MessageDialog.Confirm(
            $"Move {items.Count} {description} into \"{ViewModel.Title}\"?",
            "They leave the desktop for this paddock, and go back to the desktop " +
            "when you drag them out or close the paddock.",
            confirm: "Move");

        if (!confirmed)
            return;

        ViewModel.AddIcons(items);
        CurrentApp.DesktopIconService.NotifyShellOfDesktopChange();
    }

    private void Sort_Name(object sender, RoutedEventArgs e) => ViewModel.SortBy = SortField.Name;

    private void Sort_Date(object sender, RoutedEventArgs e) => ViewModel.SortBy = SortField.DateModified;

    private void Sort_Type(object sender, RoutedEventArgs e) => ViewModel.SortBy = SortField.FileType;

    private void Sort_Size(object sender, RoutedEventArgs e) => ViewModel.SortBy = SortField.FileSize;

    private void Sort_ToggleDirection(object sender, RoutedEventArgs e)
        => ViewModel.SortAscending = !ViewModel.SortAscending;
}
