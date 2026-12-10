using System.ComponentModel;
using System.Windows.Media;
using Paddock.Core.Services;

namespace Paddock.App.ViewModels;

/// <summary>One colour in the Appearance panel.</summary>
public sealed class ColorSwatch : INotifyPropertyChanged
{
    private bool _isSelected;

    public ColorSwatch(string name, string hex, string? automationName = null)
    {
        Name = name;
        Hex = hex;
        AutomationName = automationName ?? name;

        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        Brush = brush;
    }

    public string Name { get; }

    public string Hex { get; }

    /// <summary>Name for screen readers (and the smoke test): tints say they are tints.</summary>
    public string AutomationName { get; }

    public Brush Brush { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
                return;

            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>What a colour from the eyedropper is for.</summary>
public enum ColorTarget
{
    Background,
    IconTint,
}

/// <summary>
/// The eyedropper at the end of a row of swatches. Once it has picked a
/// colour that is none of the swatches, it shows that colour, ringed.
/// </summary>
public sealed class EyedropperChoice : INotifyPropertyChanged
{
    private static readonly Brush LightGlyph = Frozen(Colors.White);
    private static readonly Brush DarkGlyph = Frozen(Color.FromRgb(0x1C, 0x1C, 0x1E));

    private Brush? _fill;
    private Brush? _glyph;

    public EyedropperChoice(ColorTarget target, string toolTip, string automationName)
    {
        Target = target;
        ToolTip = toolTip;
        AutomationName = automationName;
    }

    public ColorTarget Target { get; }

    public string ToolTip { get; }

    public string AutomationName { get; }

    /// <summary>The picked colour, or null while a swatch (or nothing) is chosen.</summary>
    public Brush? Fill => _fill;

    /// <summary>The eyedropper glyph's colour; null to use the theme's text colour.</summary>
    public Brush? Glyph => _glyph;

    public bool IsSelected => _fill is not null;

    internal void Show(string? hex)
    {
        Brush? fill = null;
        Brush? glyph = null;

        if (HexColor.TryParse(hex, out var r, out var g, out var b))
        {
            fill = Frozen(Color.FromRgb(r, g, b));
            glyph = ColorContrast.PrefersDarkText(r, g, b, 1) ? DarkGlyph : LightGlyph;
        }

        _fill = fill;
        _glyph = glyph;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Fill)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Glyph)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
    }

    private static Brush Frozen(Color colour)
    {
        var brush = new SolidColorBrush(colour);
        brush.Freeze();
        return brush;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

/// <summary>"No tint" at the start of the tint swatches.</summary>
public sealed class NoTintChoice : INotifyPropertyChanged
{
    private bool _isSelected;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
                return;

            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
