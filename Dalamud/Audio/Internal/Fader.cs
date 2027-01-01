namespace Dalamud.Audio.Internal;

/// <summary>
/// Impl for linear volume fade.
/// </summary>
internal sealed class Fader
{
    private float target = 1;
    private double changePerSecond;

    /// <summary>
    /// Initializes a new instance of the <see cref="Fader"/> class.
    /// </summary>
    /// <param name="fadeIn">The time to reach full volume.</param>
    public Fader(TimeSpan fadeIn)
    {
        if (fadeIn <= TimeSpan.Zero)
            return;

        this.Level = 0;
        this.FadeTo(1, fadeIn);
    }

    /// <summary>
    /// Gets the current volume scalar.
    /// </summary>
    public float Level { get; private set; } = 1;

    /// <summary>
    /// Gets a value indicating whether the fade has reached silence.
    /// </summary>
    public bool IsFadedOut => this.target == 0 && this.Level == 0;

    /// <summary>
    /// Starts fading from the current level.
    /// </summary>
    /// <param name="level">The level to reach.</param>
    /// <param name="duration">The time to reach it.</param>
    public void FadeTo(float level, TimeSpan duration)
    {
        this.target = level;
        this.changePerSecond = Math.Abs(level - this.Level) / duration.TotalSeconds;
    }

    /// <summary>
    /// Advances the fade.
    /// </summary>
    /// <param name="delta">The elapsed time.</param>
    public void Advance(TimeSpan delta)
    {
        var step = (float)(this.changePerSecond * delta.TotalSeconds);

        this.Level = this.Level < this.target
                         ? Math.Min(this.Level + step, this.target)
                         : Math.Max(this.Level - step, this.target);
    }
}
