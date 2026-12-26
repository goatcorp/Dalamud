namespace Dalamud.Audio.Internal;

/// <summary>
/// Describes where an audio instance comes from.
/// </summary>
/// <param name="Session">The session that started playback.</param>
/// <param name="Clip">The clip being played or null for live streams.</param>
/// <param name="WorkingPluginId">The working plugin ID of the plugin or null for Dalamud itself.</param>
/// <param name="OwnerName">The name of the plugin.</param>
/// <param name="SourceName">A description of the audio.</param>
internal sealed record AudioOrigin(AudioSession Session, AudioClip? Clip, Guid? WorkingPluginId, string OwnerName, string SourceName);
