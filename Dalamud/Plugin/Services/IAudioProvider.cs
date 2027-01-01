using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Dalamud.Audio;

namespace Dalamud.Plugin.Services;

/// <summary>
/// Service providing audio playback.
/// Respects settings in the game client (volume, background playback, etc.)
/// </summary>
/// <remarks>
/// All playback stops and all clips are disposed when the plugin unloads.
/// </remarks>
[Experimental("Dalamud001")]
public interface IAudioProvider : IDalamudService
{
    /// <summary>
    /// Create an audio clip from an encoded audio file.
    /// </summary>
    /// <param name="path">A rooted path to the file that should be loaded.</param>
    /// <param name="loadMode">How the file should be loaded.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>An audio clip. Dispose after use.</returns>
    Task<IAudioClip> CreateFromFileAsync(
        string path,
        AudioLoadMode loadMode = AudioLoadMode.Memory,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Create an audio clip from a stream containing an encoded audio file.
    /// The stream is read to its end and decoded into memory.
    /// </summary>
    /// <param name="stream">The stream to read from.</param>
    /// <param name="ownership">What to do with the stream once the task completes.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>An audio clip. Dispose after use.</returns>
    Task<IAudioClip> CreateFromStreamAsync(
        Stream stream,
        StreamOwnership ownership = StreamOwnership.Dispose,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Create an audio clip from a stream containing raw samples.
    /// The stream is read to its end into memory. Use <see cref="PlayLive"/> for samples that are still being produced.
    /// </summary>
    /// <param name="stream">The stream to read from.</param>
    /// <param name="specs">The specifications of the samples.</param>
    /// <param name="ownership">What to do with the stream once the task completes.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>An audio clip. Dispose after use.</returns>
    Task<IAudioClip> CreateFromRawAsync(
        Stream stream,
        RawAudioSpecification specs,
        StreamOwnership ownership = StreamOwnership.Dispose,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Play raw samples from a stream while they are being produced.
    /// </summary>
    /// <remarks>
    /// The stream is read asynchronously, only slightly ahead of playback, and does not need to be seekable.
    /// Silence is played while no samples are available. Playback ends at the end of the stream, or if reading fails.
    /// </remarks>
    /// <param name="stream">The stream to read from.</param>
    /// <param name="specs">The specifications of the samples.</param>
    /// <param name="options">The playback options, or <c>null</c> for defaults.</param>
    /// <param name="ownership">What to do with the stream once playback ends.</param>
    /// <returns>The playing instance.</returns>
    /// <exception cref="ArgumentException"><see cref="AudioPlayOptions.Loop"/> is set.</exception>
    IAudioInstance PlayLive(
        Stream stream,
        RawAudioSpecification specs,
        AudioPlayOptions? options = null,
        StreamOwnership ownership = StreamOwnership.Dispose);

    /// <summary>
    /// Get the current volume for the provided mixer type.
    /// </summary>
    /// <param name="mixerType">The mixer type to query.</param>
    /// <returns>The absolute volume of the mixer, including master volume, mute and background playback settings.
    /// Always 1 for <see cref="MixerType.None"/>.</returns>
    float GetMixerVolume(MixerType mixerType);
}
