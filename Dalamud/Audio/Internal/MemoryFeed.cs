namespace Dalamud.Audio.Internal;

/// <summary>
/// Plays an audio buffer from memory.
/// </summary>
internal sealed class MemoryFeed : IAudioFeed
{
    private static readonly TimeSpan WindowDuration = TimeSpan.FromMilliseconds(50);

    private readonly AudioBuffer buffer;

    private LoopRegion? loop;
    private bool isSubmitted;

    /// <summary>
    /// Initializes a new instance of the <see cref="MemoryFeed"/> class.
    /// </summary>
    /// <param name="buffer">The buffer to play.</param>
    /// <param name="loop">The loop if any.</param>
    public MemoryFeed(AudioBuffer buffer, AudioLoop? loop)
    {
        this.buffer = buffer;

        if (loop is { } value)
            this.loop = LoopRegion.Create(value, buffer.FrameCount);
    }

    /// <inheritdoc/>
    public int SampleRate => this.buffer.SampleRate;

    /// <inheritdoc/>
    public int Channels => this.buffer.Channels;

    /// <inheritdoc/>
    public FeedStatus Feed(XAudioVoice voice)
    {
        if (this.isSubmitted)
            return voice.GetState().BuffersQueued == 0 ? FeedStatus.Finished : FeedStatus.Active;

        voice.Submit(this.buffer.Samples, this.buffer.FrameCount, this.loop);
        this.isSubmitted = true;

        return FeedStatus.Active;
    }

    /// <inheritdoc/>
    public void ExitLoop(XAudioVoice voice)
    {
        if (!this.isSubmitted)
        {
            this.loop = null;
            return;
        }

        voice.ExitLoop();
        this.loop = this.loop?.ExitAt(voice.GetState().FramesPlayed);
    }

    /// <inheritdoc/>
    public long GetPosition(long framesPlayed) => this.loop?.GetPosition(framesPlayed) ?? framesPlayed;

    /// <inheritdoc/>
    public ReadOnlySpan<float> GetSamples(long position)
    {
        var windowFrames = (int)(WindowDuration.TotalSeconds * this.SampleRate);
        var start = (int)Math.Clamp(position, 0, this.buffer.FrameCount);
        var count = Math.Min(windowFrames, this.buffer.FrameCount - start);

        return this.buffer.Samples.AsSpan(start * this.Channels, count * this.Channels);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
    }
}
