namespace Dalamud.Audio.Internal;

/// <summary>
/// The state of an XAudio voice.
/// </summary>
/// <param name="BuffersQueued">The number of unfinished buffers.</param>
/// <param name="FramesPlayed">The total number of frames played.</param>
internal readonly record struct VoiceState(int BuffersQueued, long FramesPlayed);
