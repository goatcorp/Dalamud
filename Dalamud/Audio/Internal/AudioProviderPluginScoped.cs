using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Dalamud.IoC;
using Dalamud.IoC.Internal;
using Dalamud.Plugin.Internal.Types;
using Dalamud.Plugin.Services;

namespace Dalamud.Audio.Internal;

#pragma warning disable Dalamud001

/// <summary>
/// Plugin-scoped version of the audio provider.
/// </summary>
[PluginInterface]
[ServiceManager.ScopedService]
#pragma warning disable SA1015
[ResolveVia<IAudioProvider>]
#pragma warning restore SA1015
internal sealed class AudioProviderPluginScoped : IAudioProvider, IInternalDisposableService
{
    [ServiceManager.ServiceDependency]
    private readonly AudioManager manager = Service<AudioManager>.Get();

    private readonly AudioSession session;

    [ServiceManager.ServiceConstructor]
    private AudioProviderPluginScoped(LocalPlugin plugin)
    {
        this.session = new(this.manager, plugin.EffectiveWorkingPluginId, plugin.Name);
    }

    /// <inheritdoc/>
    void IInternalDisposableService.DisposeService() => this.session.Dispose();

    /// <inheritdoc/>
    public Task<IAudioClip> CreateFromFileAsync(
        string path,
        AudioLoadMode loadMode = AudioLoadMode.Memory,
        CancellationToken cancellationToken = default) =>
        this.session.CreateFromFileAsync(path, loadMode, cancellationToken);

    /// <inheritdoc/>
    public Task<IAudioClip> CreateFromStreamAsync(
        Stream stream,
        StreamOwnership ownership = StreamOwnership.Dispose,
        CancellationToken cancellationToken = default) =>
        this.session.CreateFromStreamAsync(stream, ownership, cancellationToken);

    /// <inheritdoc/>
    public Task<IAudioClip> CreateFromRawAsync(
        Stream stream,
        RawAudioSpecification specs,
        StreamOwnership ownership = StreamOwnership.Dispose,
        CancellationToken cancellationToken = default) =>
        this.session.CreateFromRawAsync(stream, specs, ownership, cancellationToken);

    /// <inheritdoc/>
    public IAudioInstance PlayLive(
        Stream stream,
        RawAudioSpecification specs,
        AudioPlayOptions? options = null,
        StreamOwnership ownership = StreamOwnership.Dispose) =>
        this.session.PlayLive(stream, specs, options, ownership);

    /// <inheritdoc/>
    public float GetMixerVolume(MixerType mixerType) => this.session.GetMixerVolume(mixerType);
}
