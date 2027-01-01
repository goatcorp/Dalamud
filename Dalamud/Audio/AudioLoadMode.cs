namespace Dalamud.Audio;

/// <summary>
/// Specifies how an audio file is loaded.
/// </summary>
public enum AudioLoadMode
{
    /// <summary>
    /// Decode the entire file into memory.
    /// </summary>
    Memory,

    /// <summary>
    /// Decode the file during playback. Does not support <see cref="AudioPlayOptions.Loop"/>.
    /// </summary>
    Streamed,
}
