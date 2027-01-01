using System.Threading;

namespace Dalamud.Audio.Internal;

/// <summary>
/// Implementation of a clip.
/// </summary>
internal sealed class AudioClip : IAudioClip
{
    private readonly AudioSession session;

    private Func<AudioLoop?, IAudioFeed>? createFeed;

    /// <summary>
    /// Initializes a new instance of the <see cref="AudioClip"/> class.
    /// </summary>
    /// <param name="session">The session owning the clip.</param>
    /// <param name="name">A description of the audio.</param>
    /// <param name="sampleRate">The number of frames per second.</param>
    /// <param name="frameCount">The number of frames.</param>
    /// <param name="createFeed">Creates a feed for a new instance.</param>
    public AudioClip(AudioSession session, string name, int sampleRate, long frameCount, Func<AudioLoop?, IAudioFeed> createFeed)
    {
        this.session = session;
        this.Name = name;
        this.SampleRate = sampleRate;
        this.FrameCount = frameCount;
        this.createFeed = createFeed;
    }

    /// <summary>
    /// Gets a description of the audio.
    /// </summary>
    public string Name { get; }

    /// <inheritdoc/>
    public TimeSpan Duration => TimeSpan.FromSeconds((double)this.FrameCount / this.SampleRate);

    /// <inheritdoc/>
    public int SampleRate { get; }

    /// <inheritdoc/>
    public long FrameCount { get; }

    /// <inheritdoc/>
    public IAudioInstance Play(AudioPlayOptions? options = null) => this.session.Play(this, options ?? new());

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref this.createFeed, null) != null)
            this.session.Remove(this);
    }

    /// <summary>
    /// Creates a feed for a new instance.
    /// </summary>
    /// <param name="loop">The loop if wanted.</param>
    /// <returns>The feed.</returns>
    public IAudioFeed CreateFeed(AudioLoop? loop)
    {
        var create = Volatile.Read(ref this.createFeed);
        ObjectDisposedException.ThrowIf(create == null, this);

        return create(loop);
    }
}
