namespace Paddock.App.ViewModels;

/// <summary>What a drop onto a paddock carries: icons from another paddock, or files.</summary>
public sealed record DropRequest(IconDragData? Icons, IReadOnlyList<string> Files);

/// <summary>
/// Payload for dragging icons out of a paddock — into another paddock, or out
/// to the desktop. One icon, or the whole selection.
/// </summary>
[Serializable]
public class IconDragData
{
    public required string SourcePaddockId { get; init; }

    public required string[] DesktopPaths { get; init; }
}
