using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Paddock.Core.Services;
using Paddock.Shell;
using Application = System.Windows.Application;

namespace Paddock.App.Services;

/// <summary>What the tray menu can ask the app to do.</summary>
internal interface ITrayCommands
{
    void NewPaddock();
    void TogglePaddocks();
    bool PaddocksHidden { get; }

    /// <summary>The quick-hide hotkey as shown to the user ("Ctrl+F12"), or null when there is none.</summary>
    string? ToggleHotkey { get; }

    void OpenAutoOrganize();
    void RestoreAllIcons();
    void OpenSettings();
    void OpenQuickGuide();
    void OpenIconsFolder();
    void OpenDataFolder();
    void OpenLog();
    void Exit();
}

/// <summary>
/// Paddock's icon in the notification area and its menu — the only part of
/// Paddock that is always on screen. The menu is a WinForms one (WPF has no
/// tray icon), drawn in the theme's colours so it matches the paddocks'
/// own menus.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu;
    private readonly ITrayCommands _commands;
    private readonly ToolStripMenuItem _toggle;

    internal TrayIcon(ITrayCommands commands, bool dark)
    {
        _commands = commands;

        _toggle = Item("Hide Paddocks", commands.TogglePaddocks);

        var more = new ToolStripMenuItem("Troubleshooting");
        more.DropDownItems.Add(Item("Open Icons Folder", commands.OpenIconsFolder,
            "Where the icons in your paddocks are kept"));
        more.DropDownItems.Add(Item("Open Settings Folder", commands.OpenDataFolder));
        more.DropDownItems.Add(Item("Open Log", commands.OpenLog));

        _menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            ShowItemToolTips = true,
            Font = new Font("Segoe UI", 9.75f),
            Padding = new Padding(0, 4, 0, 4),
        };

        _menu.Items.AddRange(
        [
            Item("New Paddock…", commands.NewPaddock, "Draw a new paddock on the desktop"),
            _toggle,
            new ToolStripSeparator(),
            Item("Auto-Organize…", commands.OpenAutoOrganize, "Rules that put new desktop items in paddocks"),
            Item("Restore All Icons to Desktop…", commands.RestoreAllIcons, "Empties every paddock; the paddocks stay"),
            new ToolStripSeparator(),
            Item("Settings…", commands.OpenSettings),
            Item("Quick Guide", commands.OpenQuickGuide, "How to use Paddock"),
            more,
            new ToolStripSeparator(),
            Item("Exit", commands.Exit),
        ]);

        _menu.Opening += (_, _) => RefreshToggle();
        RoundWhenOpened(_menu);
        RoundWhenOpened(more.DropDown);
        ApplyTheme(dark);

        _icon = new NotifyIcon
        {
            Text = "Paddock",
            Icon = LoadIcon(),
            ContextMenuStrip = _menu,
            Visible = true,
        };

        _icon.DoubleClick += (_, _) => commands.TogglePaddocks();
    }

    /// <summary>Redraws the menu in the dark or the light theme's colours.</summary>
    internal void ApplyTheme(bool dark)
    {
        var palette = dark ? TrayPalette.Dark : TrayPalette.Light;
        var renderer = new TrayMenuRenderer(palette);

        foreach (var strip in AllMenus(_menu))
        {
            strip.Renderer = renderer;
            strip.BackColor = palette.Background;
            strip.ForeColor = palette.Text;
        }
    }

    /// <summary>A short notice from the tray icon.</summary>
    internal void Notify(string title, string text)
        => _icon.ShowBalloonTip(7000, title, text, ToolTipIcon.Info);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
    }

    /// <summary>The menu says what the item will do now, and which key does the same.</summary>
    private void RefreshToggle()
    {
        _toggle.Text = _commands.PaddocksHidden ? "Show Paddocks" : "Hide Paddocks";
        _toggle.ShortcutKeyDisplayString = _commands.ToggleHotkey;
        _toggle.ToolTipText = "Double-clicking this icon, or an empty spot on the desktop, does the same";
    }

    private static ToolStripMenuItem Item(string text, Action onClick, string? toolTip = null)
    {
        var item = new ToolStripMenuItem(text)
        {
            ToolTipText = toolTip,
            Padding = new Padding(4, 3, 4, 3),
        };

        // A failed command must not take the tray menu (or Paddock) down.
        item.Click += (_, _) =>
        {
            try
            {
                onClick();
            }
            catch (Exception ex)
            {
                Log.Error($"Tray command \"{text}\" failed.", ex);
            }
        };

        return item;
    }

    private static IEnumerable<ToolStripDropDown> AllMenus(ToolStripDropDown root)
    {
        yield return root;

        foreach (var item in root.Items.OfType<ToolStripMenuItem>())
        {
            if (!item.HasDropDownItems)
                continue;

            foreach (var nested in AllMenus(item.DropDown))
                yield return nested;
        }
    }

    /// <summary>Windows 11 rounds its own menus; ask the same for this one.</summary>
    private static void RoundWhenOpened(ToolStripDropDown menu)
        => menu.Opened += (_, _) => WindowStyles.RoundCorners(menu.Handle);

    /// <summary>
    /// The application icon at the size the notification area draws, or — if
    /// it cannot be read — the same fence drawn by hand.
    /// </summary>
    private static Icon LoadIcon()
    {
        try
        {
            var resource = Application.GetResourceStream(new Uri("pack://application:,,,/Resources/paddock.ico"));

            if (resource is not null)
            {
                using var stream = resource.Stream;
                return new Icon(stream, SystemInformation.SmallIconSize);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not load the tray icon ({ex.Message}); drawing one instead.");
        }

        return DrawIcon();
    }

    private static Icon DrawIcon()
    {
        const int size = 32;
        using var bitmap = new Bitmap(size, size);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        using var tile = new SolidBrush(Color.FromArgb(10, 132, 255));
        using var tilePath = TrayMenuRenderer.RoundedRect(new Rectangle(0, 0, size, size), 7);
        g.FillPath(tile, tilePath);

        using var rail = new Pen(Color.FromArgb(200, 255, 255, 255), 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(rail, 6, 13, 26, 13);
        g.DrawLine(rail, 6, 19, 26, 19);

        using var post = new Pen(Color.White, 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        foreach (var x in new[] { 9, 16, 23 })
            g.DrawLine(post, x, 8, x, 24);

        // The HICON behind this is owned by the process for its whole lifetime.
        return Icon.FromHandle(bitmap.GetHicon());
    }
}

/// <summary>The handful of colours the tray menu is drawn in.</summary>
internal sealed record TrayPalette(
    Color Background,
    Color Border,
    Color Text,
    Color Disabled,
    Color Highlight,
    Color HighlightText,
    Color Separator)
{
    // The same values as the WPF menus (Resources/Themes): keep them in step.
    internal static readonly TrayPalette Dark = new(
        Background: Color.FromArgb(0x25, 0x25, 0x27),
        Border: Color.FromArgb(0x48, 0x48, 0x4A),
        Text: Color.FromArgb(0xF2, 0xF2, 0xF7),
        Disabled: Color.FromArgb(0x7C, 0x7C, 0x80),
        Highlight: Color.FromArgb(0x0A, 0x84, 0xFF),
        HighlightText: Color.White,
        Separator: Color.FromArgb(0x45, 0x45, 0x48));

    internal static readonly TrayPalette Light = new(
        Background: Color.FromArgb(0xFB, 0xFB, 0xFD),
        Border: Color.FromArgb(0xD1, 0xD1, 0xD6),
        Text: Color.FromArgb(0x1C, 0x1C, 0x1E),
        Disabled: Color.FromArgb(0x8E, 0x8E, 0x93),
        Highlight: Color.FromArgb(0x00, 0x7A, 0xFF),
        HighlightText: Color.White,
        Separator: Color.FromArgb(0xE5, 0xE5, 0xEA));
}

/// <summary>
/// Draws the tray menu flat, in the theme's colours, with a rounded
/// highlight — in place of WinForms' grey gradient look.
/// </summary>
internal sealed class TrayMenuRenderer(TrayPalette palette) : ToolStripProfessionalRenderer
{
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var brush = new SolidBrush(palette.Background);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        using var pen = new Pen(palette.Border);
        e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Enabled || !IsHighlighted(e.Item))
            return;

        var bounds = new Rectangle(4, 0, e.Item.Width - 8, e.Item.Height);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

        using var path = RoundedRect(bounds, 5);
        using var brush = new SolidBrush(palette.Highlight);
        e.Graphics.FillPath(brush, path);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = !e.Item.Enabled
            ? palette.Disabled
            : IsHighlighted(e.Item) ? palette.HighlightText : palette.Text;

        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = e.Item is not null && IsHighlighted(e.Item) ? palette.HighlightText : palette.Text;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        var y = e.Item.Height / 2;
        using var pen = new Pen(palette.Separator);
        e.Graphics.DrawLine(pen, 12, y, e.Item.Width - 12, y);
    }

    /// <summary>Under the pointer, or the parent of a submenu that is open.</summary>
    private static bool IsHighlighted(ToolStripItem item)
        => item.Selected || item is ToolStripMenuItem { HasDropDownItems: true, DropDown.Visible: true };

    internal static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        var d = radius * 2;
        path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
