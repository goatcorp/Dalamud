using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

using Dalamud.Configuration.Internal;
using Dalamud.Utility;

using JetBrains.Annotations;

using Newtonsoft.Json;

namespace Dalamud.Plugin.Internal.Types.Manifest;

/// <summary>
/// Information about a plugin, packaged in a json file with the DLL. This variant includes additional information such as
/// if the plugin is disabled and if it was installed from a testing URL. This is designed for use with manifests on disk.
/// </summary>
[UsedImplicitly]
internal record RemotePluginManifest : PluginManifest
{
    private bool isAvailableForTesting;

    /// <summary>
    /// Gets or sets the plugin repository this manifest came from. Used in reporting which third party repo a manifest
    /// may have come from in the plugins available view. This functionality should not be included in the plugin master.
    /// </summary>
    [JsonIgnore]
    public PluginRepository SourceRepo { get; set; } = null!;

    /// <summary>
    /// Gets or sets the changelog to be shown when obtaining the testing version of the plugin.
    /// </summary>
    public string? TestingChangelog { get; set; }

    /// <summary>
    /// Gets the additional testing tracks of the plugin.
    /// </summary>
    public List<PluginTestingTrack>? TestingTracks { get; init; }

    /// <summary>
    /// Gets all testing tracks with their effective versions, starting with the one from <see cref="PluginManifest.DownloadLinkTesting"/>.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<PluginTestingTrack> EffectiveTestingTracks { get; private set; } = [];

    /// <summary>
    /// Gets a value indicating whether any testing track of this plugin is available.
    /// </summary>
    [JsonIgnore]
    public override bool IsAvailableForTesting => this.isAvailableForTesting;

    /// <summary>
    /// Gets a value indicating whether the testing track currently applied to this manifest is available.
    /// </summary>
    [JsonIgnore]
    public bool IsAppliedTrackAvailable => base.IsAvailableForTesting;

    /// <summary>
    /// Get the API level of the normal or testing version.
    /// </summary>
    /// <param name="useTesting">Whether to get the API level of the testing version.</param>
    /// <returns>The API level.</returns>
    public int GetApiLevel(bool useTesting)
        => useTesting ? this.TestingDalamudApiLevel ?? this.DalamudApiLevel : this.DalamudApiLevel;

    // Not cached lazily, as that would change the hash code of this record while it is used as a dictionary key.
    [OnDeserialized]
    private void CacheTestingInformation(StreamingContext context)
    {
        this.EffectiveTestingTracks =
            (this.TestingTracks ?? [])
            .Where(x => x.DalamudApiLevel != null)
            .Prepend(new PluginTestingTrack { Name = PluginTestingOptIn.DefaultBranch, Link = this.DownloadLinkTesting, DalamudApiLevel = this.TestingDalamudApiLevel })
            .Where(x => !x.Name.IsNullOrEmpty() && !x.Link.IsNullOrEmpty())
            .DistinctBy(x => x.Name)
            .Select(x => x with { AssemblyVersion = x.AssemblyVersion ?? this.TestingAssemblyVersion })
            .ToArray();
        this.isAvailableForTesting = this.EffectiveTestingTracks.Any(x => x.AssemblyVersion > this.AssemblyVersion &&
                                                                          x.DalamudApiLevel == PluginManager.DalamudApiLevel);
    }
}
