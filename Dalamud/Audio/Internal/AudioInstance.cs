using System.Threading;

namespace Dalamud.Audio.Internal;

/// <summary>
/// Implementation of an audio instance.
/// </summary>
internal sealed class AudioInstance : IAudioInstance
{
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(2);

    private readonly Lock faderLock = new();
    private readonly Fader fader;
    private readonly IAudioFeed feed;
    private readonly Action wakePlayer;

    private XAudioVoice? voice;
    private bool isVoiceRunning;
    private long framesPlayed;
    private TimeSpan stalledTime;

    private long position;
    private float volume;
    private float appliedVolume;
    private volatile bool isPaused;
    private volatile bool isExitingLoop;
    private volatile bool isEnded;
    private volatile bool isAborted;

    /// <summary>
    /// Initializes a new instance of the <see cref="AudioInstance"/> class.
    /// </summary>
    /// <param name="origin">Where the instance comes from.</param>
    /// <param name="feed">The feed to play, owned by the instance.</param>
    /// <param name="options">The playback options.</param>
    /// <param name="wakePlayer">Called to apply changes when any settings change.</param>
    public AudioInstance(AudioOrigin origin, IAudioFeed feed, AudioPlayOptions options, Action wakePlayer)
    {
        this.Origin = origin;
        this.Mixer = options.Mixer;
        this.feed = feed;
        this.volume = options.Volume;
        this.fader = new(options.FadeIn);
        this.wakePlayer = wakePlayer;
    }

    /// <inheritdoc/>
    public event Action<IAudioInstance>? Completed;

    /// <summary>
    /// Gets where the instance comes from.
    /// </summary>
    public AudioOrigin Origin { get; }

    /// <summary>
    /// Gets the mixer controlling the volume.
    /// </summary>
    public MixerType Mixer { get; }

    /// <inheritdoc/>
    public TimeSpan Position => TimeSpan.FromSeconds((double)Interlocked.Read(ref this.position) / this.feed.SampleRate);

    /// <inheritdoc/>
    public bool IsPlaying => !this.isEnded;

    /// <inheritdoc/>
    public bool IsPaused => this.isPaused && !this.isEnded;

    /// <inheritdoc/>
    public float Volume
    {
        get => Volatile.Read(ref this.volume);
        set
        {
            CheckVolume(value);
            Volatile.Write(ref this.volume, value);
            this.wakePlayer();
        }
    }

    /// <summary>
    /// Throws if a volume is not valid.
    /// </summary>
    /// <param name="value">The volume to check.</param>
    public static void CheckVolume(float value)
    {
        if (!float.IsFinite(value) || value < 0)
            throw new ArgumentOutOfRangeException(nameof(value), value, "The volume must be finite and not negative.");
    }

    /// <inheritdoc/>
    public void Pause()
    {
        this.isPaused = true;
        this.wakePlayer();
    }

    /// <inheritdoc/>
    public void Resume()
    {
        this.isPaused = false;
        this.wakePlayer();
    }

    /// <inheritdoc/>
    public void ExitLoop()
    {
        this.isExitingLoop = true;
        this.wakePlayer();
    }

    /// <inheritdoc/>
    public void Stop(TimeSpan fadeOut = default)
    {
        if (fadeOut <= TimeSpan.Zero || this.isPaused)
        {
            this.isEnded = true;
            this.wakePlayer();
            return;
        }

        lock (this.faderLock)
            this.fader.FadeTo(0, fadeOut);
    }

    /// <summary>
    /// Stops playback without raising <see cref="Completed"/>.
    /// </summary>
    public void Abort()
    {
        this.isAborted = true;
        this.Completed = null;
        this.Stop();
    }

    /// <summary>
    /// Raises <see cref="Completed"/>.
    /// </summary>
    public void RaiseCompleted()
    {
        if (!this.isAborted)
            this.Completed?.Invoke(this);
    }

    /// <summary>
    /// Gets the current peak level.
    /// </summary>
    /// <returns>The level after applying all volumes from 0 to 1.</returns>
    public float GetLevel()
    {
        if (this.isPaused || this.isEnded)
            return 0;

        var peak = 0f;
        foreach (var sample in this.feed.GetSamples(Interlocked.Read(ref this.position)))
        {
            var amplitude = Math.Abs(sample);
            if (amplitude > peak)
                peak = amplitude;
        }

        return peak * Volatile.Read(ref this.appliedVolume);
    }

    /// <summary>
    /// Advances playback.
    /// </summary>
    /// <param name="engine">The engine to play on.</param>
    /// <param name="delta">The time since the last update.</param>
    /// <param name="outputVolume">The volume set by the user.</param>
    /// <returns>The current status.</returns>
    public InstanceStatus Update(XAudioEngine engine, TimeSpan delta, float outputVolume)
    {
        // TODO Can only be called from playback thread, assert?

        if (this.isEnded)
            return InstanceStatus.Ended;

        if (this.voice == null)
        {
            this.voice = engine.CreateVoice(this.feed.SampleRate, this.feed.Channels);
            delta = TimeSpan.Zero;
        }

        if (this.isExitingLoop)
        {
            this.isExitingLoop = false;
            this.feed.ExitLoop(this.voice);
        }

        var feedStatus = this.feed.Feed(this.voice);
        var state = this.voice.GetState();
        Interlocked.Exchange(ref this.position, this.feed.GetPosition(state.FramesPlayed));

        if (feedStatus == FeedStatus.Finished || !this.TryFade(delta, out var fadeLevel))
        {
            this.isEnded = true;
            return InstanceStatus.Ended;
        }

        var newVolume = outputVolume * this.Volume * fadeLevel;
        this.voice.SetVolume(newVolume);
        Volatile.Write(ref this.appliedVolume, newVolume);

        this.ApplyPause(this.voice);

        return this.CheckProgress(state, delta);
    }

    /// <summary>
    /// Frees all resources.
    /// </summary>
    public void Release()
    {
        // TODO Can only be called from playback thread, assert?

        this.isEnded = true;
        this.voice?.Dispose();
        this.voice = null;
        this.feed.Dispose();
    }

    private bool TryFade(TimeSpan delta, out float level)
    {
        lock (this.faderLock)
        {
            if (!this.isPaused)
                this.fader.Advance(delta);

            level = this.fader.Level;
            return !this.fader.IsFadedOut;
        }
    }

    private void ApplyPause(XAudioVoice target)
    {
        if (this.isVoiceRunning != this.isPaused)
            return;

        if (this.isPaused)
            target.Pause();
        else
            target.Start();

        this.isVoiceRunning = !this.isVoiceRunning;
    }

    private InstanceStatus CheckProgress(VoiceState state, TimeSpan delta)
    {
        var isWaiting = !this.isVoiceRunning || state.BuffersQueued == 0;

        this.stalledTime = isWaiting || state.FramesPlayed != this.framesPlayed
                               ? TimeSpan.Zero
                               : this.stalledTime + delta;

        this.framesPlayed = state.FramesPlayed;

        return this.stalledTime > StallTimeout ? InstanceStatus.Stalled : InstanceStatus.Active;
    }
}
