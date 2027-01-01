namespace Dalamud.Audio;

/// <summary>
/// Describes raw interleaved audio samples.
/// </summary>
/// <param name="SampleRate">The number of frames per second.</param>
/// <param name="Channels">The number of channels.</param>
/// <param name="Format">The format of each sample.</param>
public readonly record struct RawAudioSpecification(int SampleRate, int Channels, SampleFormat Format);
