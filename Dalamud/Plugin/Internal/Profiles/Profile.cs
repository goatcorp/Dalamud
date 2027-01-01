using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Dalamud.Configuration.Internal;
using Dalamud.Logging.Internal;
using Dalamud.Utility;

namespace Dalamud.Plugin.Internal.Profiles;

/// <summary>
/// Class representing a single runtime profile.
/// </summary>
internal class Profile
{
    private static readonly ModuleLog Log = ModuleLog.Create<Profile>();

    private readonly ProfileManager manager;
    private readonly ProfileModelV1 modelV1;

    private readonly Dictionary<Guid, bool> ephemeralWantOverrides = new();
    private readonly Lock profileLock = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="Profile"/> class.
    /// </summary>
    /// <param name="manager">The manager this profile belongs to.</param>
    /// <param name="model">The model this profile is tied to.</param>
    /// <param name="isDefaultProfile">Whether this profile is the default profile.</param>
    /// <param name="isBoot">Whether this profile was initialized during bootup.</param>
    public Profile(ProfileManager manager, ProfileModel model, bool isDefaultProfile, bool isBoot)
    {
        this.manager = manager;
        this.IsDefaultProfile = isDefaultProfile;
        this.modelV1 = model as ProfileModelV1 ??
                       throw new ArgumentException("Model was null or unhandled version");

        // We don't actually enable plugins here, PM will do it on bootup
        if (isDefaultProfile)
        {
            // Default profile cannot be disabled
            this.IsEnabled = this.modelV1.IsEnabled = true;
            this.Name = this.modelV1.Name = "DEFAULT";
        }
        else if (isBoot)
        {
            if (this.StartupPolicy == ProfileModelV1.ProfileStartupPolicy.AlwaysEnable)
            {
                this.IsEnabled = true;
                Log.Verbose("{Guid} set enabled because always enable", this.modelV1.Guid);
            }
            else if (this.StartupPolicy == ProfileModelV1.ProfileStartupPolicy.AlwaysDisable)
            {
                this.IsEnabled = false;
                Log.Verbose("{Guid} set disabled because always disable", this.modelV1.Guid);
            }
            else if (this.StartupPolicy == ProfileModelV1.ProfileStartupPolicy.RememberState)
            {
                this.IsEnabled = this.modelV1.IsEnabled;
                Log.Verbose("{Guid} set enabled because remember", this.modelV1.Guid);
            }
            else
            {
                throw new ArgumentOutOfRangeException(nameof(this.StartupPolicy));
            }
        }
        else
        {
            Log.Verbose("{Guid} not enabled", this.modelV1.Guid);
        }

        Log.Verbose("Init profile {Guid} ({Name}) enabled:{Enabled} policy:{Policy} plugins:{NumPlugins} wants enable:{Status} with character filter:{EnableForCharacters} enabled characters:{NumEnabledCharacters}",
                    this.modelV1.Guid,
                    this.modelV1.Name,
                    this.modelV1.IsEnabled,
                    this.modelV1.StartupPolicy,
                    this.modelV1.Plugins.Count,
                    this.IsEnabled,
                    this.modelV1.EnableForCharacters,
                    this.modelV1.EnabledCharacters?.Count ?? 0);
    }

    /// <summary>
    /// Gets or sets this profile's name.
    /// </summary>
    public string Name
    {
        get => this.modelV1.Name;
        set
        {
            this.modelV1.Name = value;
            Service<DalamudConfiguration>.Get().QueueSave();
        }
    }

    /// <summary>
    /// Gets or sets a value indicating whether this profile shall always be enabled at boot.
    /// </summary>
    public ProfileModelV1.ProfileStartupPolicy StartupPolicy
    {
        get => this.modelV1.StartupPolicy ?? ProfileModelV1.ProfileStartupPolicy.RememberState;
        set
        {
            this.modelV1.StartupPolicy = value;
            Service<DalamudConfiguration>.Get().QueueSave();
        }
    }

    /// <summary>
    /// Gets this profile's guid.
    /// </summary>
    public Guid Guid => this.modelV1.Guid;

    /// <summary>
    /// Gets a value indicating whether this profile is currently enabled.
    /// </summary>
    public bool IsEnabled { get; private set; }

    /// <summary>
    /// Gets a value indicating whether this profile is the default profile.
    /// </summary>
    public bool IsDefaultProfile { get; }

    /// <summary>
    /// Gets all plugins declared in this profile.
    /// </summary>
    public IEnumerable<ProfilePluginEntry> Plugins
    {
        get
        {
            using (this.profileLock.EnterScope())
                return this.modelV1.Plugins.Select(x => new ProfilePluginEntry(x.InternalName, x.WorkingPluginId, x.IsEnabled)).ToList();
        }
    }

    /// <summary>
    /// Gets this profile's underlying model.
    /// </summary>
    public ProfileModel Model => this.modelV1;

    /// <summary>
    /// Get a disposable that will lock the plugin list while it is not disposed.
    /// You must NEVER use this in async code.
    /// </summary>
    /// <returns>The aforementioned disposable.</returns>
    public IDisposable GetSyncScope() => new ScopedSyncRoot(this);

    /// <summary>
    /// Set this profile's state. This cannot be called for the default profile.
    /// This will block until all states have been applied.
    /// </summary>
    /// <param name="enabled">Whether the profile is enabled.</param>
    /// <param name="apply">Whether the current state should immediately be applied.</param>
    /// <exception cref="InvalidOperationException">Thrown when an untoggleable profile is toggled.</exception>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    public async Task SetStateAsync(bool enabled, bool apply = true)
    {
        if (this.IsDefaultProfile)
            throw new InvalidOperationException("Cannot set state of default profile");

        Debug.Assert(this.IsEnabled != enabled, "Trying to set state of a profile to the same state");
        this.IsEnabled = this.modelV1.IsEnabled = enabled;
        Log.Verbose("Set state {State} for {Guid}", enabled, this.modelV1.Guid);

        Service<DalamudConfiguration>.Get().QueueSave();

        if (apply)
            await this.manager.ApplyAllWantStatesAsync("SetStateAsync");
    }

    /// <summary>
    /// Check if this profile contains a specific plugin, and if it is enabled.
    /// </summary>
    /// <param name="workingPluginId">The ID of the plugin.</param>
    /// <returns>Null if this profile does not declare the plugin, true if the profile declares the plugin and wants it enabled, false if the profile declares the plugin and does not want it enabled.</returns>
    public bool? WantsPlugin(Guid workingPluginId)
    {
        using (this.profileLock.EnterScope())
        {
            if (this.ephemeralWantOverrides.TryGetValue(workingPluginId, out var overrideState))
            {
                return overrideState;
            }

            var entry = this.modelV1.Plugins.FirstOrDefault(x => x.WorkingPluginId == workingPluginId);
            return entry?.IsEnabled;
        }
    }

    /// <summary>
    /// Override the state of a particular plugin in this profile without modifying the profile itself.
    /// The plugin must already be in the profile. Does not apply.
    /// </summary>
    /// <param name="workingPluginId">The ID of the plugin.</param>
    /// <param name="state">Whether the plugin should be enabled.</param>
    /// <exception cref="PluginNotFoundException">Thrown if the plugin is not present in the profile.</exception>
    public void SetEphemeralOverride(Guid workingPluginId, bool state)
    {
        if (this.modelV1.Plugins.All(x => x.WorkingPluginId != workingPluginId))
            throw new PluginNotFoundException(workingPluginId);

        lock (this.ephemeralWantOverrides)
        {
            this.ephemeralWantOverrides[workingPluginId] = state;
        }
    }

    /// <summary>
    /// Add a plugin to this profile with the desired state, or change the state of a plugin in this profile.
    /// This will block until all states have been applied.
    /// </summary>
    /// <param name="workingPluginId">The ID of the plugin.</param>
    /// <param name="internalName">The internal name of the plugin, if available.</param>
    /// <param name="state">Whether the plugin should be enabled.</param>
    /// <param name="apply">Whether the current state should immediately be applied.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    public async Task AddOrUpdateAsync(Guid workingPluginId, string? internalName, bool state, bool apply = true)
    {
        Debug.Assert(workingPluginId != Guid.Empty, "Trying to add plugin with empty guid");

        using (this.profileLock.EnterScope())
        {
            var existing = this.modelV1.Plugins.FirstOrDefault(x => x.WorkingPluginId == workingPluginId);
            if (existing != null)
            {
                existing.IsEnabled = state;
            }
            else
            {
                this.modelV1.Plugins.Add(new ProfileModelV1.ProfileModelV1Plugin
                {
                    InternalName = internalName,
                    WorkingPluginId = workingPluginId,
                    IsEnabled = state,
                });
            }
        }

        Log.Information("Adding plugin {Plugin}({Guid}) to profile {Profile} with state {State}", internalName, workingPluginId, this.Guid, state);

        this.ClearEphemeralOverride(workingPluginId);

        // We need to remove this plugin from the default profile, if it declares it.
        if (!this.IsDefaultProfile && this.manager.DefaultProfile.WantsPlugin(workingPluginId) != null)
        {
            Log.Information("=> Removing plugin {Plugin}({Guid}) from default profile", internalName, workingPluginId);
            await this.manager.DefaultProfile.RemoveAsync(workingPluginId, false);
        }

        Service<DalamudConfiguration>.Get().QueueSave();

        if (apply)
            await this.manager.ApplyAllWantStatesAsync("AddOrUpdateAsync");
    }

    /// <summary>
    /// Remove a plugin from this profile.
    /// This will block until all states have been applied.
    /// </summary>
    /// <param name="workingPluginId">The ID of the plugin.</param>
    /// <param name="apply">Whether the current state should immediately be applied.</param>
    /// <param name="checkDefault">
    /// Whether to throw when a plugin is removed from the default profile, without being in another profile.
    /// Used to prevent orphan plugins, but can be ignored when cleaning up old entries.
    /// </param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    public async Task RemoveAsync(Guid workingPluginId, bool apply = true, bool checkDefault = true)
    {
        ProfileModelV1.ProfileModelV1Plugin entry;
        using (this.profileLock.EnterScope())
        {
            entry = this.modelV1.Plugins.FirstOrDefault(x => x.WorkingPluginId == workingPluginId)
                ?? throw new PluginNotFoundException(workingPluginId);
            if (!this.modelV1.Plugins.Remove(entry))
                throw new Exception("Couldn't remove plugin from model collection");
        }

        Log.Information("Removing plugin {Plugin}({Guid}) from profile {Profile}", entry.InternalName, entry.WorkingPluginId, this.Guid);

        this.ClearEphemeralOverride(workingPluginId);

        // We need to add this plugin back to the default profile, if we were the last profile to have it.
        if (!this.manager.IsInAnyProfile(workingPluginId))
        {
            if (!this.IsDefaultProfile)
            {
                Log.Information("=> Adding plugin {Plugin}({Guid}) back to default profile", entry.InternalName, entry.WorkingPluginId);
                await this.manager.DefaultProfile.AddOrUpdateAsync(workingPluginId, entry.InternalName, this.IsEnabled && entry.IsEnabled, false);
            }
            else if (checkDefault)
            {
                throw new PluginNotInDefaultProfileException(workingPluginId.ToString());
            }
        }

        Service<DalamudConfiguration>.Get().QueueSave();

        if (apply)
            await this.manager.ApplyAllWantStatesAsync("RemoveAsync");
    }

    /// <summary>
    /// Point an entry of this profile to another installation of the same plugin while keeping its state. Does not apply.
    /// </summary>
    /// <param name="internalName">The internal name of the plugin.</param>
    /// <param name="oldWorkingPluginId">The ID the entry currently has.</param>
    /// <param name="newWorkingPluginId">The ID of the installed plugin.</param>
    /// <exception cref="PluginNotFoundException">Thrown if the entry is not present in the profile.</exception>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    public async Task RelinkAsync(string internalName, Guid oldWorkingPluginId, Guid newWorkingPluginId)
    {
        using (this.profileLock.EnterScope())
        {
            var entry = this.modelV1.Plugins.FirstOrDefault(x => x.InternalName == internalName && x.WorkingPluginId == oldWorkingPluginId)
                ?? throw new PluginNotFoundException(internalName);

            if (this.modelV1.Plugins.Any(x => x.WorkingPluginId == newWorkingPluginId))
                this.modelV1.Plugins.Remove(entry);
            else
                entry.WorkingPluginId = newWorkingPluginId;
        }

        Log.Information("Relinked plugin {Plugin} from {OldGuid} to {NewGuid} in profile {Profile}", internalName, oldWorkingPluginId, newWorkingPluginId, this.Guid);

        this.ClearEphemeralOverride(oldWorkingPluginId);

        if (!this.IsDefaultProfile && this.manager.IsInDefaultProfile(newWorkingPluginId))
            await this.manager.DefaultProfile.RemoveAsync(newWorkingPluginId, false);

        Service<DalamudConfiguration>.Get().QueueSave();
    }

    /// <summary>
    /// Check if this profile wants to be active based on the current game state and its policy.
    /// Separate from <see cref="IsEnabled"/> - a profile may be enabled, but not want to be active in the current game state.
    /// </summary>
    /// <param name="currentCharacterContentId">The content ID of the character we are logged in with, or about to log in with.</param>
    /// <returns>Whether the profile wants to be active.</returns>
    public bool CheckWantsActiveFromGameState(ulong currentCharacterContentId)
    {
        if (!this.modelV1.EnableForCharacters)
            return true;

        return this.modelV1.EnabledCharacters?.Any(x => x.ContentId == currentCharacterContentId) == true;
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
        using (this.profileLock.EnterScope())
        {
            foreach (var plugin in this.modelV1.Plugins)
            {
                // TODO: What should happen if a profile has a GUID locked in, but the plugin
                // is not installed anymore? That probably means that the user uninstalled the plugin
                // and is now reinstalling it. We should still satisfy that and update the ID.

                if (plugin.InternalName == internalName && plugin.WorkingPluginId == Guid.Empty)
                {
                    plugin.WorkingPluginId = newGuid;
                    Log.Information("Migrated profile {Profile} plugin {Name} to guid {Guid}", this, internalName, newGuid);
                }
            }
        }

        Service<DalamudConfiguration>.Get().QueueSave();
    }

    /// <inheritdoc/>
    public override string ToString() => $"{this.Guid} ({this.Name})";

    private void ClearEphemeralOverride(Guid workingPluginId)
    {
        lock (this.ephemeralWantOverrides)
        {
            if (this.ephemeralWantOverrides.Remove(workingPluginId))
            {
                Log.Information("=> Removing ephemeral override for plugin {Guid} in profile {Profile}", workingPluginId, this.Guid);
            }
        }
    }
}

/// <summary>
/// Exception indicating an issue during a profile operation.
/// </summary>
internal abstract class ProfileOperationException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ProfileOperationException"/> class.
    /// </summary>
    /// <param name="message">Message to pass on.</param>
    protected ProfileOperationException(string message)
        : base(message)
    {
    }
}

/// <summary>
/// Exception indicating that a plugin was not found in the default profile.
/// </summary>
internal sealed class PluginNotInDefaultProfileException : ProfileOperationException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PluginNotInDefaultProfileException"/> class.
    /// </summary>
    /// <param name="internalName">The internal name of the plugin causing the error.</param>
    public PluginNotInDefaultProfileException(string internalName)
        : base($"The plugin '{internalName}' is not in the default profile, and cannot be removed")
    {
    }
}

/// <summary>
/// Exception indicating that the plugin was not found.
/// </summary>
internal sealed class PluginNotFoundException : ProfileOperationException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PluginNotFoundException"/> class.
    /// </summary>
    /// <param name="internalName">The internal name of the plugin causing the error.</param>
    public PluginNotFoundException(string internalName)
        : base($"The plugin '{internalName}' was not found in the profile")
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PluginNotFoundException"/> class.
    /// </summary>
    /// <param name="workingPluginId">The ID of the plugin causing the error.</param>
    public PluginNotFoundException(Guid workingPluginId)
        : base($"The plugin '{workingPluginId}' was not found in the profile")
    {
    }
}
