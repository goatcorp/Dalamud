using System.Numerics;

using FFXIVClientStructs.FFXIV.Client.Graphics;

namespace Dalamud.Utility;

#pragma warning disable SA1101

/// <summary>
/// Extension methods for byte colors.
/// </summary>
public static class ByteColorExtensions
{
    extension(ByteColor color)
    {
        /// <summary>
        /// Converts a ByteColor to a Vector4 with ranges 0.0f to 1.0f.
        /// </summary>
        /// <returns>A vector with expected values between 0.0f and 1.0f.</returns>
        public Vector4 ToVector4()
            => new(color.R / 255.0f, color.G / 255.0f, color.B / 255.0f, color.A / 255.0f);
    }
}
