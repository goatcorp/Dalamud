using System.Drawing;
using System.Numerics;

namespace Dalamud.Interface.Internal.Badge;

/// <summary>
/// Represents information about a badge.
/// </summary>
/// <param name="Name">Name of the badge.</param>
/// <param name="Description">Description of the badge.</param>
/// <param name="Artist">Name of the artist or null.</param>
/// <param name="IconIndex">Icon index.</param>
/// <param name="IconBounds">Non-transparent area of the icon in pixels.</param>
/// <param name="UnlockSha256">Sha256 hash of the unlock password.</param>
/// <param name="UnlockMethod">How the badge is unlocked.</param>
internal record BadgeInfo(
    Func<string> Name,
    Func<string> Description,
    string? Artist,
    int IconIndex,
    Rectangle IconBounds,
    string UnlockSha256,
    BadgeUnlockMethod UnlockMethod)
{
    private const float BadgeWidth = 904;
    private const float BadgeHeight = 1118;
    private const float BodySize = 512;
    private const float BadgesPerRow = 2;

    /// <summary>
    /// Gets the size to draw a whole icon at. Includes the parts sticking out.
    /// </summary>
    /// <param name="bodySize">Desired on-screen size of the actual badge.</param>
    /// <returns>Size of the icon.</returns>
    public static Vector2 GetIconSize(float bodySize)
        => new Vector2(BadgeWidth, BadgeHeight) * (bodySize / BodySize);

    /// <summary>
    /// Gets the UV coordinates for the badge icon in the atlas.
    /// </summary>
    /// <param name="atlasWidthPx">Width of the atlas.</param>
    /// <param name="atlasHeightPx">Height of the atlas.</param>
    /// <returns>UV coordinates.</returns>
    public (Vector2 Uv0, Vector2 Uv1) GetIconUv(float atlasWidthPx, float atlasHeightPx)
    {
        // Calculate row and column from icon index
        var col = this.IconIndex % (int)BadgesPerRow;
        var row = this.IconIndex / (int)BadgesPerRow;

        // Calculate pixel positions
        var x0 = col * BadgeWidth;
        var y0 = row * BadgeHeight;
        var x1 = x0 + BadgeWidth;
        var y1 = y0 + BadgeHeight;

        // Convert to UV coordinates (0.0 to 1.0)
        var uv0 = new Vector2(x0 / atlasWidthPx, y0 / atlasHeightPx);
        var uv1 = new Vector2(x1 / atlasWidthPx, y1 / atlasHeightPx);

        return (uv0, uv1);
    }

    /// <summary>
    /// Gets the UV for the badge icon in the atlas.
    /// </summary>
    /// <param name="atlasSize">Size of the atlas.</param>
    /// <returns>UV.</returns>
    public (Vector2 Uv0, Vector2 Uv1) GetTrimmedIconUv(Vector2 atlasSize)
    {
        var cellUv0 = this.GetIconUv(atlasSize.X, atlasSize.Y).Uv0;
        var uv0 = cellUv0 + (new Vector2(this.IconBounds.Left, this.IconBounds.Top) / atlasSize);
        var uv1 = cellUv0 + (new Vector2(this.IconBounds.Right, this.IconBounds.Bottom) / atlasSize);

        return (uv0, uv1);
    }
}
