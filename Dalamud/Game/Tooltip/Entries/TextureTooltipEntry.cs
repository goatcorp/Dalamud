using System.Numerics;

using Dalamud.Game.Tooltip.StyleOptions;
using Dalamud.Interface.Textures.TextureWraps;

namespace Dalamud.Game.Tooltip.Entries;

/// <summary>
/// Internal class representing the data from a plugin to add a texture entry.
/// </summary>
internal class TextureTooltipEntry : TooltipEntry
{
    /// <summary>
    /// Gets or sets the image path.
    /// </summary>
    public required IDalamudTextureWrap Texture { get; set; }

    /// <summary>
    /// Gets or sets the image size.
    /// </summary>
    public Vector2 Size { get; set; } = Vector2.Zero;

    /// <summary>
    /// Gets or sets the image node options.
    /// </summary>
    public ImageOptions Options { get; set; } = new();
}
