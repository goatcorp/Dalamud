namespace Dalamud.Audio.Internal;

/// <summary>
/// The status of an audio instance.
/// </summary>
internal enum InstanceStatus
{
    /// <summary>
    /// Playback continues.
    /// </summary>
    Active,

    /// <summary>
    /// Playback has ended.
    /// </summary>
    Ended,

    /// <summary>
    /// The output device no longer consumes samples.
    /// </summary>
    Stalled,
}
