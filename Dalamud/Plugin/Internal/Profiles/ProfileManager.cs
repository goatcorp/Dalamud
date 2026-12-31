using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using CheapLoc;

using Dalamud.Configuration.Internal;
using Dalamud.Game.Player;
using Dalamud.Logging.Internal;
using Dalamud.Utility;

using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace Dalamud.Plugin.Internal.Profiles;

/// <summary>
/// Class responsible for managing plugin profiles.
/// </summary>
[ServiceManager.BlockingEarlyLoadedService($"Data provider for {nameof(PluginManager)}.")]
internal partial class ProfileManager : IServiceType
{
    private static readonly ModuleLog Log = ModuleLog.Create<ProfileManager>();
    private static readonly TimeSpan BusyPollInterval = TimeSpan.FromMilliseconds(100);

    private readonly DalamudConfiguration config;

    private readonly List<Profile> profiles = [];
    private readonly Lock profilesLock = new();

    private volatile bool isBusy = false;
    private Task? bootReapplyTask;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProfileManager"/> class.
    /// </summary>
    /// <param name="config">Dalamud config.</param>
    [ServiceManager.ServiceConstructor]
    public ProfileManager(DalamudConfiguration config)
    {
        this.config = config;

        this.LoadProfilesFromConfigInitially();
    }

    /// <summary>
    /// Gets the default profile.
    /// </summary>
    public Profile DefaultProfile
    {
        get
        {
            using (this.profilesLock.EnterScope())
                return this.profiles.First(x => x.IsDefaultProfile);
        }
    }

    /// <summary>
    /// Gets all profiles, including the default profile.
    /// </summary>
    public IEnumerable<Profile> Profiles => this.profiles;

    /// <summary>
    /// Gets a value indicating whether the profile manager is busy enabling/disabling plugins.
    /// </summary>
    public bool IsBusy => this.isBusy;

    /// <summary>
    /// Get a disposable that will lock the profile list while it is not disposed.
    /// You must NEVER use this in async code.
    /// </summary>
    /// <returns>The aforementioned disposable.</returns>
    public IDisposable GetSyncScope() => new ScopedSyncRoot(this.profiles);

    /// <summary>
    /// Check if any enabled profile wants a specific plugin enabled.
    /// </summary>
    /// <param name="workingPluginId">The ID of the plugin.</param>
    /// <param name="internalName">The internal name of the plugin, if available.</param>
    /// <param name="defaultState">The state the plugin shall be in, if it needs to be added.</param>
    /// <param name="addIfNotDeclared">Whether the plugin should be added to the default preset, if it's not present in any preset.</param>
    /// <returns>Whether the plugin shall be enabled.</returns>
    public async Task<bool> GetWantStateAsync(Guid workingPluginId, string? internalName, bool defaultState, bool addIfNotDeclared = true)
    {
        var want = false;
        var wasInAnyProfile = false;

        var currentCharacterContentId = FindApplicableContentIdFromGameState() ?? 0;

        using (this.profilesLock.EnterScope())
        {
            foreach (var profile in this.profiles)
            {
                var profileWantsActive
                    = profile.IsEnabled && profile.CheckWantsActiveFromGameState(currentCharacterContentId);

                var pluginStateInProfile = profile.WantsPlugin(workingPluginId);
                if (pluginStateInProfile.HasValue)
                {
                    want = want || (profileWantsActive && pluginStateInProfile.Value);
                    wasInAnyProfile = true;
                }
            }
        }

        if (!wasInAnyProfile && addIfNotDeclared)
        {
            Log.Warning("{Guid}({InternalName}) was not in any profile, adding to default with {Default}", workingPluginId, internalName, defaultState);
            await this.DefaultProfile.AddOrUpdateAsync(workingPluginId, internalName, defaultState, false);

            return defaultState;
        }

        return want;
    }

    /// <summary>
    /// Check whether a plugin is declared in any profile.
    /// </summary>
    /// <param name="workingPluginId">The ID of the plugin.</param>
    /// <returns>Whether the plugin is in any profile.</returns>
    public bool IsInAnyProfile(Guid workingPluginId)
    {
        using (this.profilesLock.EnterScope())
            return this.profiles.Any(x => x.WantsPlugin(workingPluginId) != null);
    }

    /// <summary>
    /// Check whether a plugin is only in the default profile.
    /// A plugin can never be in the default profile if it is in any other profile.
    /// </summary>
    /// <param name="workingPluginId">The ID of the plugin.</param>
    /// <returns>Whether the plugin is in the default profile.</returns>
    public bool IsInDefaultProfile(Guid workingPluginId)
        => this.DefaultProfile.WantsPlugin(workingPluginId) != null;

    /// <summary>
    /// Add a new profile.
    /// </summary>
    /// <returns>The added profile.</returns>
    public Profile AddNewProfile()
    {
        var model = new ProfileModelV1
        {
            Guid = Guid.NewGuid(),
            Name = this.GenerateUniqueProfileName(Loc.Localize("PluginProfilesNewProfile", "New Collection")),
            IsEnabled = true,
        };

        this.config.SavedProfiles!.Add(model);
        this.config.QueueSave();

        var profile = new Profile(this, model, false, false);
        using (this.profilesLock.EnterScope())
            this.profiles.Add(profile);

        return profile;
    }

    /// <summary>
    /// Clone a specified profile.
    /// </summary>
    /// <param name="toClone">The profile to clone.</param>
    /// <returns>The newly cloned profile.</returns>
    public Profile CloneProfile(Profile toClone)
    {
        return this.ImportProfile(toClone.Model.SerializeForShare()) ?? throw new Exception("New profile was null while cloning");
    }

    /// <summary>
    /// Import a profile with a sharing string.
    /// </summary>
    /// <param name="data">The sharing string to import.</param>
    /// <returns>The imported profile, or null, if the string was invalid.</returns>
    public Profile? ImportProfile(string data)
    {
        var newModel = ProfileModel.Deserialize(data);
        if (newModel == null)
            return null;

        newModel.Guid = Guid.NewGuid();
        newModel.Name = this.GenerateUniqueProfileName(newModel.Name.IsNullOrEmpty() ? "Unknown Collection" : newModel.Name);
        if (newModel is ProfileModelV1 modelV1)
        {
            // Disable it
            modelV1.IsEnabled = false;

            // Try to find matching plugins for all plugins in the profile
            var pm = Service<PluginManager>.Get();
            foreach (var plugin in modelV1.Plugins)
            {
                var installedPlugin = pm.InstalledPlugins.FirstOrDefault(x => x.Manifest.InternalName == plugin.InternalName);
                if (installedPlugin != null)
                {
                    Log.Information("Satisfying plugin {InternalName} for profile {Name} with {Guid}", plugin.InternalName, newModel.Name, installedPlugin.EffectiveWorkingPluginId);
                    plugin.WorkingPluginId = installedPlugin.EffectiveWorkingPluginId;
                }
                else
                {
                    Log.Warning("Couldn't find plugin {InternalName} for profile {Name}", plugin.InternalName, newModel.Name);
                    plugin.WorkingPluginId = Guid.Empty;
                }
            }
        }
        else
        {
            throw new InvalidOperationException("Unsupported profile model version");
        }

        this.config.SavedProfiles!.Add(newModel);
        this.config.QueueSave();

        var profile = new Profile(this, newModel, false, false);
        using (this.profilesLock.EnterScope())
            this.profiles.Add(profile);

        return profile;
    }

    /// <summary>
    /// Go through all profiles and plugins, and enable/disable plugins they want active.
    /// This will block until all plugins have been loaded/reloaded.
    /// </summary>
    /// <remarks>
    /// We skip plugins that are still getting loaded from boot. States are applied again when boot plugin load has
    /// finished and the returned task includes that time, so it will resolve once we are sure that all profile
    /// ops are applied.
    /// </remarks>
    /// <param name="reason">The reason for why we are applying states.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    public async Task ApplyAllWantStatesAsync(string reason)
    {
        var isBooting = !Service<PluginManager>.Get().BootPluginsReady;

        if (Interlocked.Exchange(ref this.isBusy, true))
            throw new Exception("Already busy, this must not run in parallel. Check before starting another apply!");

        await this.ApplyAndReleaseAsync(reason);

        if (!isBooting)
            return;

        Task reapplyTask;
        using (this.profilesLock.EnterScope())
            reapplyTask = this.bootReapplyTask ??= Task.Run(this.ReapplyAfterBootAsync);

        await reapplyTask;
    }

    /// <summary>
    /// Delete a profile.
    /// </summary>
    /// <remarks>
    /// You should definitely apply states after this. It doesn't do it for you.
    /// </remarks>
    /// <param name="profile">The profile to delete.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    public async Task DeleteProfileAsync(Profile profile)
    {
        // We need to remove all plugins from the profile first, so that they are re-added to the default profile if needed
        foreach (var plugin in profile.Plugins.ToArray())
        {
            await profile.RemoveAsync(plugin.WorkingPluginId, false);
        }

        if (!this.config.SavedProfiles!.Remove(profile.Model))
            throw new Exception("Couldn't remove profile from models");

        using (this.profilesLock.EnterScope())
        {
            if (!this.profiles.Remove(profile))
                throw new Exception("Couldn't remove runtime profile");
        }

        this.config.QueueSave();
    }

    /// <summary>
    /// This function tries to migrate all plugins with this internalName which do not have
    /// a GUID to the specified GUID.
    /// This is best-effort and will probably work well for anyone that only uses regular plugins.
    /// </summary>
    /// <param name="internalName">InternalName of the plugin to migrate.</param>
    /// <param name="newGuid">Guid to use.</param>
    public void MigrateProfilesToGuidsForPlugin(string internalName, Guid newGuid)
    {
        using (this.profilesLock.EnterScope())
        {
            foreach (var profile in this.profiles)
                profile.MigrateProfilesToGuidsForPlugin(internalName, newGuid);
        }
    }

    /// <summary>
    /// Validate profiles for errors.
    /// </summary>
    /// <exception cref="Exception">Thrown when a profile is not sane.</exception>
    public void ParanoiaValidateProfiles()
    {
        foreach (var profile in this.profiles)
        {
            var seenIds = new List<Guid>();

            foreach (var pluginEntry in profile.Plugins)
            {
                if (seenIds.Contains(pluginEntry.WorkingPluginId))
                    throw new Exception($"Plugin '{pluginEntry.WorkingPluginId}'('{pluginEntry.InternalName}') is twice in profile '{profile.Guid}'('{profile.Name}')");

                seenIds.Add(pluginEntry.WorkingPluginId);
            }
        }
    }

    // Find either the content ID of the currently logged in character, or the content ID of the character that is selected on the lobby screen
    private static unsafe ulong? FindApplicableContentIdFromGameState()
    {
        var cid = Service<PlayerState>.GetNullable()?.ContentId;

        if (cid != null && cid != 0)
            return cid;

        var agentLobby = AgentLobby.Instance();
        if (agentLobby == null)
            return null;

        if (agentLobby->HoveredCharacterContentId != 0)
            return agentLobby->HoveredCharacterContentId;

        return null;
    }

    [GeneratedRegex(@" \(.* Mix\)")]
    private static partial Regex MixRegex();

    private async Task ReapplyAfterBootAsync()
    {
        await Service<PluginManager>.Get().WaitForBootLoadAsync();

        while (Interlocked.Exchange(ref this.isBusy, true))
            await Task.Delay(BusyPollInterval);

        await this.ApplyAndReleaseAsync("Boot finished");
    }

    private async Task ApplyAndReleaseAsync(string reason)
    {
        try
        {
            await this.ApplyWantStatesAsync(reason);
        }
        finally
        {
            this.isBusy = false;
        }
    }

    private async Task ApplyWantStatesAsync(string reason)
    {
        var currentCharacterContentId = FindApplicableContentIdFromGameState();

        Log.Information("Getting want states... (reason={Reason}, cid={ContentId})", reason, currentCharacterContentId);

        List<ProfilePluginEntry> wantActive;
        using (this.profilesLock.EnterScope())
        {
            wantActive = this.profiles
                             .Where(x => x.IsEnabled && x.CheckWantsActiveFromGameState(currentCharacterContentId ?? 0))
                             .SelectMany(profile => profile.Plugins.Where(plugin => profile.WantsPlugin(plugin.WorkingPluginId) == true))
                             .Distinct().ToList();
        }

        foreach (var profilePluginEntry in wantActive)
        {
            Log.Information("\t=> Want {Name}({WorkingPluginId})", profilePluginEntry.InternalName, profilePluginEntry.WorkingPluginId);
        }

        Log.Information("Applying want states... (reason={Reason})", reason);

        var tasks = new List<Task>();

        var pm = Service<PluginManager>.Get();
        var bootPaths = pm.PendingBootPlugins.Select(x => x.DllFile.FullName).ToHashSet();
        foreach (var installedPlugin in pm.InstalledPlugins)
        {
            if (bootPaths.Contains(installedPlugin.DllFile.FullName))
            {
                Log.Information("\t=> {Name} still loading from boot, skipping for now", installedPlugin.Manifest.InternalName);
                continue;
            }

            var wantThis = wantActive.Any(x => x.WorkingPluginId == installedPlugin.EffectiveWorkingPluginId);
            switch (wantThis)
            {
                case true when !installedPlugin.IsLoaded:
                    if (installedPlugin.ApplicableForAutomaticLoads)
                    {
                        Log.Information("\t=> Enabling {Name}", installedPlugin.Manifest.InternalName);
                        tasks.Add(installedPlugin.LoadAsync(PluginLoadReason.Installer));
                    }
                    else
                    {
                        Log.Warning("\t=> {Name} wanted active, but not applicable", installedPlugin.Manifest.InternalName);
                    }

                    break;
                case false when installedPlugin.IsLoaded:
                    Log.Information("\t=> Disabling {Name}", installedPlugin.Manifest.InternalName);
                    tasks.Add(installedPlugin.UnloadAsync());
                    break;
            }
        }

        // This is probably not ideal... Might need to rethink the error handling strategy for this.
        try
        {
            await Task.WhenAll(tasks.ToArray());
        }
        catch (Exception e)
        {
            Log.Error(e, "Couldn't apply state for one or more plugins");
        }

        Log.Information("Applied! (reason={Reason})", reason);
    }

    private string GenerateUniqueProfileName(string startingWith)
    {
        if (this.profiles.All(x => x.Name != startingWith))
            return startingWith;

        startingWith = MixRegex().Replace(startingWith, string.Empty);

        while (true)
        {
            var newName = $"{startingWith} ({CultureInfo.InvariantCulture.TextInfo.ToTitleCase(Util.GetRandomName())} Mix)";

            if (this.profiles.All(x => x.Name != newName))
                return newName;
        }
    }

    private void LoadProfilesFromConfigInitially()
    {
        this.config.DefaultProfile ??= new ProfileModelV1();
        this.profiles.Add(new Profile(this, this.config.DefaultProfile, true, true));

        this.config.SavedProfiles ??= [];
        foreach (var profileModel in this.config.SavedProfiles)
        {
            this.profiles.Add(new Profile(this, profileModel, false, true));
        }

        this.config.QueueSave();
    }
}
