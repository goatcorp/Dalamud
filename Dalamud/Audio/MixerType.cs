namespace Dalamud.Audio;

/// <summary>
/// Types of mixers in the game client.
/// </summary>
public enum MixerType
{
    /// <summary>
    /// Ignore all game sound settings, including master volume/mute and window focus.
    /// </summary>
    None,

    /// <summary>
    /// Master volume only.
    /// </summary>
    Global,

    /// <summary>
    /// Background music.
    /// </summary>
    Bgm,

    /// <summary>
    /// Sound effects.
    /// </summary>
    SoundEffects,

    /// <summary>
    /// Character voices.
    /// </summary>
    Voice,

    /// <summary>
    /// System sounds.
    /// </summary>
    System,

    /// <summary>
    /// Environment sounds.
    /// </summary>
    Environment,

    /// <summary>
    /// Performance sounds.
    /// </summary>
    Performance,
}
