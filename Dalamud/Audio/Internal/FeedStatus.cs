namespace Dalamud.Audio.Internal;

/// <summary>
/// The status of an audio feed.
/// </summary>
internal enum FeedStatus
{
    /// <summary>
    /// There is more to play.
    /// </summary>
    Active,

    /// <summary>
    /// Everything has been played.
    /// </summary>
    Finished,
}
