namespace Dalamud.Plugin.Internal.Types.Manifest;

/// <summary>
/// Information about a testing track offered by a plugin.
/// </summary>
internal record PluginTestingTrack
{
    /// <summary>
    /// Gets the name of the track.
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// Gets the download link used to get the testing version of the plugin on this track.
    /// </summary>
    public string Link { get; init; } = string.Empty;

    /// <summary>
    /// Gets the assembly version of the plugin on this track.
    /// Defaults to <see cref="PluginManifest.TestingAssemblyVersion"/> if not specified.
    /// </summary>
    public Version? AssemblyVersion { get; init; }

    /// <summary>
    /// Gets the API level the plugin on this track is compatible with.
    /// Tracks that do not specify one are rejected.
    /// </summary>
    public int? DalamudApiLevel { get; init; }
}
