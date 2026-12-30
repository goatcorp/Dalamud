namespace Dalamud.Configuration.Internal;

/// <summary>
/// Represents a plugin that has opted in to testing.
/// </summary>
internal record PluginTestingOptIn
{
    /// <summary>
    /// The branch representing the testing version from <see cref="Plugin.Internal.Types.PluginManifest.DownloadLinkTesting"/>.
    /// </summary>
    public const string DefaultBranch = "testing-live";

    /// <summary>
    /// The branch representing the normal version. Empty, since a testing track can never have an empty name.
    /// </summary>
    public const string StableBranch = "";

    /// <summary>
    /// Initializes a new instance of the <see cref="PluginTestingOptIn"/> class.
    /// </summary>
    /// <param name="internalName">The internal name of the plugin.</param>
    /// <param name="branch">The name of the testing track to use.</param>
    public PluginTestingOptIn(string internalName, string branch = DefaultBranch)
    {
        this.InternalName = internalName;
        this.Branch = branch;
    }

    /// <summary>
    /// Gets the internal name of the plugin to test.
    /// </summary>
    public string InternalName { get; private set; }

    /// <summary>
    /// Gets the testing branch to use.
    /// </summary>
    public string Branch { get; private set; }
}
