using Dalamud.Plugin.Services;

namespace Dalamud.Game.Tooltip.Enums;

/// <summary>
/// For use with <see cref="ITooltip"/>,
/// allows users of the API to anchor their images to any of the 3 available sides.
/// </summary>
public enum ImageAlignment
{
    /// <summary>
    /// Aligns the image to the left (default behavior).
    /// </summary>
    Left,

    /// <summary>
    /// Aligns the image to be centered.
    /// </summary>
    Centered,

    /// <summary>
    /// Aligns the image to the right.
    /// </summary>
    Right,
}
