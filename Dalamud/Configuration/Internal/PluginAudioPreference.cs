namespace Dalamud.Configuration.Internal;

/// <summary>
/// Class representing user audio settings for a plugin.
/// </summary>
internal class PluginAudioPreference
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PluginAudioPreference"/> class.
    /// </summary>
    /// <param name="workingPluginId">The working plugin ID representing the plugin.</param>
    public PluginAudioPreference(Guid workingPluginId)
    {
        this.WorkingPluginId = workingPluginId;
    }

    /// <summary>
    /// Gets or sets the unique ID representing the plugin.
    /// </summary>
    public Guid WorkingPluginId { get; set; }

    /// <summary>
    /// Gets or sets the volume scalar.
    /// </summary>
    public float Volume { get; set; } = 1.0f;

    /// <summary>
    /// Gets or sets a value indicating whether the plugin is muted.
    /// </summary>
    public bool IsMuted { get; set; }
}
