namespace Dalamud.Configuration.Internal;

/// <summary>
/// Represents the changelog of an installed plugin version.
/// </summary>
/// <param name="Version">The version the changelog belongs to.</param>
/// <param name="Text">The changelog text.</param>
internal record InstalledPluginChangelog(Version Version, string Text);
