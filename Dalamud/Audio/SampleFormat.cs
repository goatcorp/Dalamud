namespace Dalamud.Audio;

/// <summary>
/// Formats of raw audio samples in little endian.
/// </summary>
public enum SampleFormat
{
    /// <summary>
    /// Unsigned 8-bit integer.
    /// </summary>
    Pcm8,

    /// <summary>
    /// Signed 16-bit integer.
    /// </summary>
    Pcm16,

    /// <summary>
    /// Signed 24-bit integer packed in 3 bytes.
    /// </summary>
    Pcm24,

    /// <summary>
    /// Signed 32-bit integer.
    /// </summary>
    Pcm32,

    /// <summary>
    /// 32-bit IEEE float from -1 to 1.
    /// </summary>
    Float32,
}
