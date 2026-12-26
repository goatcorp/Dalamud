using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

using Dalamud.Configuration.Internal;
using Dalamud.Game;
using Dalamud.Logging.Internal;
using Dalamud.Plugin.Services;

namespace Dalamud.Audio.Internal;

/// <summary>
/// Plays audio for all plugins.
/// </summary>
[ServiceManager.EarlyLoadedService]
internal sealed class AudioManager : IInternalDisposableService
{
    private static readonly ModuleLog Log = ModuleLog.Create<AudioManager>();

    private readonly Framework framework;
    private readonly DalamudConfiguration configuration;

    private readonly GameMixer gameMixer = new();
    private readonly AudioPlayer player;
    private readonly ConcurrentDictionary<Guid, byte> activePlugins = new();

    private volatile Dictionary<Guid, float> pluginVolumes = [];

    [ServiceManager.ServiceConstructor]
    private AudioManager(Framework framework, DalamudConfiguration configuration)
    {
        this.framework = framework;
        this.configuration = configuration;
        this.player = new(this.GetVolume, this.OnEnded);

        this.LoadPreferences();
        this.framework.Update += this.OnUpdate;
    }

    /// <inheritdoc/>
    void IInternalDisposableService.DisposeService()
    {
        this.framework.Update -= this.OnUpdate;
        this.player.Dispose();
    }

    /// <summary>
    /// Gets the current volume of a mixer.
    /// </summary>
    /// <param name="mixer">The mixer.</param>
    /// <returns>The volume, not including per-plugin preferences.</returns>
    public float GetMixerVolume(MixerType mixer) => this.gameMixer.GetVolume(mixer);

    /// <summary>
    /// Gets all instances that have not ended.
    /// </summary>
    /// <returns>The instances.</returns>
    public AudioInstance[] GetInstances() => this.player.GetInstances();

    /// <summary>
    /// Gets all plugins that have played audio since the game started.
    /// </summary>
    /// <returns>The working plugin IDs of the plugins.</returns>
    public ICollection<Guid> GetActivePlugins() => this.activePlugins.Keys;

    /// <summary>
    /// Gets the current peak level of a plugin.
    /// </summary>
    /// <param name="workingPluginId">The working plugin ID of the plugin.</param>
    /// <returns>The level of the loudest instance playing in the plugin from 0 to 1.</returns>
    public float GetPluginLevel(Guid workingPluginId) =>
        this.GetInstances()
            .Where(x => x.Origin.WorkingPluginId == workingPluginId)
            .Select(x => x.GetLevel())
            .DefaultIfEmpty()
            .Max();

    /// <summary>
    /// Starts playback.
    /// </summary>
    /// <param name="origin">Where the audio comes from.</param>
    /// <param name="feed">The feed to play.</param>
    /// <param name="options">The playback options.</param>
    /// <returns>The playing instance.</returns>
    public AudioInstance Play(AudioOrigin origin, IAudioFeed feed, AudioPlayOptions options)
    {
        var instance = new AudioInstance(origin, feed, options, this.player.Wake);

        try
        {
            this.player.Add(instance);

            if (origin.WorkingPluginId is { } pluginId)
                this.activePlugins.TryAdd(pluginId, 0);

            return instance;
        }
        catch
        {
            feed.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Applies the saved per-plugin preferences.
    /// </summary>
    public void LoadPreferences() => this.ApplyPreferences(this.configuration.PluginAudioPreferences);

    /// <summary>
    /// Applies per-plugin preferences without saving them.
    /// </summary>
    /// <param name="preferences">The preferences to apply.</param>
    public void ApplyPreferences(IEnumerable<PluginAudioPreference> preferences)
    {
        var volumes = new Dictionary<Guid, float>();

        foreach (var preference in preferences)
            volumes[preference.WorkingPluginId] = preference.IsMuted ? 0 : preference.Volume;

        this.pluginVolumes = volumes;
        this.player.Wake();
    }

    private void OnUpdate(IFramework updatedFramework) => this.gameMixer.Update();

    private float GetVolume(AudioInstance instance)
    {
        var mixerVolume = this.gameMixer.GetVolume(instance.Mixer);

        return instance.Origin.WorkingPluginId is { } id && this.pluginVolumes.TryGetValue(id, out var pluginVolume)
                   ? mixerVolume * pluginVolume
                   : mixerVolume;
    }

    private void OnEnded(AudioInstance instance) => this.framework.RunOnFrameworkThread(() =>
    {
        try
        {
            instance.RaiseCompleted();
        }
        catch (Exception e)
        {
            Log.Error(e, "Exception in {Event} handler of {Owner}", nameof(IAudioInstance.Completed), instance.Origin.OwnerName);
        }
    });
}
