namespace Dalamud.Audio.Internal;

/// <summary>
/// Supplies a voice with samples.
/// </summary>
internal interface IAudioFeed : IDisposable
{
    /// <summary>
    /// Gets the number of frames per second.
    /// </summary>
    int SampleRate { get; }

    /// <summary>
    /// Gets the number of channels.
    /// </summary>
    int Channels { get; }

    /// <summary>
    /// Queues more samples if necessary.
    /// </summary>
    /// <param name="voice">The voice to supply.</param>
    /// <returns>Whether there is anything left to play.</returns>
    FeedStatus Feed(XAudioVoice voice);

    /// <summary>
    /// Leaves the current loop at its end.
    /// </summary>
    /// <param name="voice">The supplied voice.</param>
    void ExitLoop(XAudioVoice voice);

    /// <summary>
    /// Gets the playback position.
    /// </summary>
    /// <param name="framesPlayed">The total number of frames played.</param>
    /// <returns>The position in frames.</returns>
    long GetPosition(long framesPlayed);

    /// <summary>
    /// Gets the samples around a playback position.
    /// </summary>
    /// <param name="position">The position in frames.</param>
    /// <returns>The samples.</returns>
    ReadOnlySpan<float> GetSamples(long position);
}
