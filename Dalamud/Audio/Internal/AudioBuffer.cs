namespace Dalamud.Audio.Internal;

/// <summary>
/// Record holding decoded audio in memory.
/// </summary>
/// <param name="Samples">The interleaved samples in a pinned array that may be longer than needed.</param>
/// <param name="FrameCount">The number of valid frames.</param>
/// <param name="SampleRate">The number of frames per second.</param>
/// <param name="Channels">The number of channels.</param>
internal sealed record AudioBuffer(float[] Samples, int FrameCount, int SampleRate, int Channels);
