namespace Dalamud.Audio;

/// <summary>
/// A single playback of an <see cref="IAudioClip"/> or a live stream.
/// </summary>
/// <remarks>
/// All of the methods here do nothing once the playback has ended. You can call anything here from any thread.
/// </remarks>
public interface IAudioInstance
{
    /// <summary>
    /// Raised once on the framework thread when playback ends for any reason, except when the plugin unloads.
    /// </summary>
    event Action<IAudioInstance> Completed;

    /// <summary>
    /// Gets the playback position. This jumps when looping.
    /// For live streams, this is the total duration played.
    /// </summary>
    TimeSpan Position { get; }

    /// <summary>
    /// Gets a value indicating whether playback has not ended yet. Remains true while paused.
    /// </summary>
    bool IsPlaying { get; }

    /// <summary>
    /// Gets a value indicating whether playback is paused.
    /// </summary>
    bool IsPaused { get; }

    /// <summary>
    /// Gets or sets the volume scalar applied on top of the mixer volume.
    /// </summary>
    float Volume { get; set; }

    /// <summary>
    /// Pause playback.
    /// </summary>
    void Pause();

    /// <summary>
    /// Resume playback.
    /// </summary>
    void Resume();

    /// <summary>
    /// Finish the current pass of the loop, then play the rest of the clip.
    /// Does nothing when not looping.
    /// </summary>
    void ExitLoop();

    /// <summary>
    /// Stop playback.
    /// </summary>
    /// <param name="fadeOut">The fade-out duration. Stops instantly by default.</param>
    void Stop(TimeSpan fadeOut = default);
}
