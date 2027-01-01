namespace Dalamud.Audio;

/// <summary>
/// Specifies what happens to a stream once it's not needed anymore (playback ended).
/// </summary>
public enum StreamOwnership
{
    /// <summary>
    /// Dispose the stream (including on failure).
    /// </summary>
    Dispose,

    /// <summary>
    /// Leave the stream open.
    /// </summary>
    LeaveOpen,
}
