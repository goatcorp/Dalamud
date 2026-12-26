namespace Dalamud.Audio.Internal;

/// <summary>
/// A validated audio loop region.
/// </summary>
/// <param name="Start">The first frame of the region.</param>
/// <param name="End">The frame after the last frame of the region.</param>
/// <param name="Repeats">How often playback jumps back to the start.</param>
internal readonly record struct LoopRegion(long Start, long End, long Repeats)
{
    /// <summary>
    /// The value of <see cref="Repeats"/> for endless loops.
    /// </summary>
    public const long Endless = long.MaxValue;

    /// <summary>
    /// Gets the number of frames in the region.
    /// </summary>
    public long Length => this.End - this.Start;

    /// <summary>
    /// Validates a loop against a clip.
    /// </summary>
    /// <param name="loop">The loop to validate.</param>
    /// <param name="frameCount">The number of frames in the clip.</param>
    /// <returns>The validated region.</returns>
    /// <exception cref="ArgumentException">The loop does not fit the clip.</exception>
    public static LoopRegion Create(AudioLoop loop, long frameCount)
    {
        var end = loop.EndFrame ?? frameCount;

        if (loop.StartFrame < 0 || end > frameCount || loop.StartFrame >= end)
            throw new ArgumentException($"Loop region {loop.StartFrame}..{end} does not fit a clip of {frameCount} frames.", nameof(loop));

        if (loop.RepeatCount is < 1 or > AudioLoop.MaxRepeatCount)
            throw new ArgumentException($"{nameof(AudioLoop.RepeatCount)} must be between 1 and {AudioLoop.MaxRepeatCount}.", nameof(loop));

        return new(loop.StartFrame, end, loop.RepeatCount ?? Endless);
    }

    /// <summary>
    /// Gets how often playback has jumped back, assuming it never leaves the loop.
    /// </summary>
    /// <param name="framesPlayed">The total number of frames played.</param>
    /// <returns>The number of jumps.</returns>
    public long CountJumps(long framesPlayed) =>
        framesPlayed < this.Start ? 0 : (framesPlayed - this.Start) / this.Length;

    /// <summary>
    /// Gets the position in the clip.
    /// </summary>
    /// <param name="framesPlayed">The total number of frames played.</param>
    /// <returns>The current frame.</returns>
    public long GetPosition(long framesPlayed) =>
        framesPlayed - (Math.Min(this.CountJumps(framesPlayed), this.Repeats) * this.Length);

    /// <summary>
    /// Ends the loop after the current one.
    /// </summary>
    /// <param name="framesPlayed">The total number of frames played.</param>
    /// <returns>The shortened region.</returns>
    public LoopRegion ExitAt(long framesPlayed) =>
        this with { Repeats = Math.Min(this.CountJumps(framesPlayed), this.Repeats) };
}
