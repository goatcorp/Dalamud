namespace Dalamud.Audio;

/// <summary>
/// An audio clip that can be played any number of times, and at the same time.
/// </summary>
/// <remarks>
/// Disposing the clip instantly stops all of its instances.
/// </remarks>
public interface IAudioClip : IDisposable
{
    /// <summary>
    /// Gets the total duration at 1x speed, excluding loops.
    /// </summary>
    /// <remarks>
    /// This is estimated for <see cref="AudioLoadMode.Streamed"/> or zero if the file doesn't specify a duration.
    /// </remarks>
    TimeSpan Duration { get; }

    /// <summary>
    /// Gets the number of frames per second.
    /// </summary>
    int SampleRate { get; }

    /// <summary>
    /// Gets the total number of frames.
    /// </summary>
    /// <remarks>
    /// This is estimated for <see cref="AudioLoadMode.Streamed"/> or zero if the file doesn't specify it.
    /// </remarks>
    long FrameCount { get; }

    /// <summary>
    /// Play this audio clip.
    /// </summary>
    /// <param name="options">The playback options, or null for defaults.</param>
    /// <returns>The playing instance.</returns>
    /// <exception cref="ArgumentException">The loop region is invalid or the clip does not support loops.</exception>
    /// <exception cref="ObjectDisposedException">The clip was disposed.</exception>
    IAudioInstance Play(AudioPlayOptions? options = null);
}
