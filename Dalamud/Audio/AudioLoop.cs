namespace Dalamud.Audio;

/// <summary>
/// Describes a loop region. The default value loops the entire clip forever.
/// </summary>
/// <remarks>
/// Positions are in frames (one sample per channel) at <see cref="IAudioClip.SampleRate"/>.
/// Audio before the region plays once as an intro and audio after it plays when the loop ends.
/// </remarks>
/// <param name="StartFrame">The first frame of the region.</param>
/// <param name="EndFrame">The frame after the last frame of the region, or null for the end of the clip.</param>
/// <param name="RepeatCount">
/// How often to jump back to the start, from 1 to <see cref="MaxRepeatCount"/> or null to loop until stopped.
/// </param>
public readonly record struct AudioLoop(long StartFrame = 0, long? EndFrame = null, int? RepeatCount = null)
{
    /// <summary>
    /// The highest supported finite <see cref="RepeatCount"/>.
    /// </summary>
    public const int MaxRepeatCount = 254;
}
