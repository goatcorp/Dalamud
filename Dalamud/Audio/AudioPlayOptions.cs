namespace Dalamud.Audio;

/// <summary>
/// Options for audio playback.
/// </summary>
public sealed record AudioPlayOptions
{
    /// <summary>
    /// Gets the game mixer to obtain volume information from.
    /// </summary>
    public MixerType Mixer { get; init; } = MixerType.System;

    /// <summary>
    /// Gets the initial <see cref="IAudioInstance.Volume"/>.
    /// </summary>
    public float Volume { get; init; } = 1.0f;

    /// <summary>
    /// Gets the loop region, or null to play once.
    /// Only supported by clips loaded into memory.
    /// </summary>
    public AudioLoop? Loop { get; init; }

    /// <summary>
    /// Gets the fade-in duration.
    /// </summary>
    public TimeSpan FadeIn { get; init; }
}
