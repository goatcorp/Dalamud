using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Dalamud.Plugin.Services;

using TerraFX.Interop.DirectX;

namespace Dalamud.Audio.Internal;

#pragma warning disable Dalamud001

/// <summary>
/// The audio clips and instances for a single plugin.
/// </summary>
internal sealed class AudioSession : IAudioProvider, IDisposable
{
    private readonly AudioManager manager;
    private readonly Guid? workingPluginId;
    private readonly string ownerName;

    private readonly Lock sync = new();
    private readonly HashSet<AudioClip> clips = [];

    private bool isDisposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="AudioSession"/> class.
    /// </summary>
    /// <param name="manager">The audio manager.</param>
    /// <param name="workingPluginId">The working ID of the plugin or null for Dalamud itself.</param>
    /// <param name="ownerName">The name of the plugin.</param>
    public AudioSession(AudioManager manager, Guid? workingPluginId, string ownerName)
    {
        this.manager = manager;
        this.workingPluginId = workingPluginId;
        this.ownerName = ownerName;
    }

    /// <inheritdoc/>
    public Task<IAudioClip> CreateFromFileAsync(
        string path,
        AudioLoadMode loadMode = AudioLoadMode.Memory,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        if (!Path.IsPathFullyQualified(path))
            throw new ArgumentException("The path must be rooted.", nameof(path));

        if (!Enum.IsDefined(loadMode))
            throw new ArgumentOutOfRangeException(nameof(loadMode), loadMode, null);

        return Task.Run(() => this.OpenFile(path, loadMode, cancellationToken), cancellationToken);
    }

    /// <inheritdoc/>
    public Task<IAudioClip> CreateFromStreamAsync(
        Stream stream,
        StreamOwnership ownership = StreamOwnership.Dispose,
        CancellationToken cancellationToken = default)
    {
        CheckStream(stream);

        return Task.Run(() => this.LoadAsync("Stream", stream, ownership, AudioLoader.DecodeAsync(stream, cancellationToken)));
    }

    /// <inheritdoc/>
    public Task<IAudioClip> CreateFromRawAsync(
        Stream stream,
        RawAudioSpecification specs,
        StreamOwnership ownership = StreamOwnership.Dispose,
        CancellationToken cancellationToken = default)
    {
        CheckStream(stream);
        CheckSpecs(specs);

        return Task.Run(() => this.LoadAsync("Raw samples", stream, ownership, AudioLoader.ReadRawAsync(stream, specs, cancellationToken)));
    }

    /// <inheritdoc/>
    public IAudioInstance PlayLive(
        Stream stream,
        RawAudioSpecification specs,
        AudioPlayOptions? options = null,
        StreamOwnership ownership = StreamOwnership.Dispose)
    {
        CheckStream(stream);
        CheckSpecs(specs);

        options ??= new();
        CheckOptions(options);

        if (options.Loop != null)
            throw new ArgumentException("Live streams cannot loop.", nameof(options));

        return this.Start(null, "Live stream", options, () => PipeFeed.FromStream(stream, specs, ownership));
    }

    /// <inheritdoc/>
    public float GetMixerVolume(MixerType mixerType) => this.manager.GetMixerVolume(mixerType);

    /// <summary>
    /// Plays a clip.
    /// </summary>
    /// <param name="clip">The clip to play.</param>
    /// <param name="options">The playback options.</param>
    /// <returns>The playing instance.</returns>
    public IAudioInstance Play(AudioClip clip, AudioPlayOptions options)
    {
        CheckOptions(options);

        return this.Start(clip, clip.Name, options, () => clip.CreateFeed(options.Loop));
    }

    /// <summary>
    /// Forgets a disposed clip and stops its instances.
    /// </summary>
    /// <param name="clip">The clip to remove.</param>
    public void Remove(AudioClip clip)
    {
        lock (this.sync)
        {
            this.clips.Remove(clip);

            foreach (var instance in this.manager.GetInstances().Where(x => x.Origin.Clip == clip))
                instance.Stop();
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (this.sync)
        {
            if (this.isDisposed)
                return;

            this.isDisposed = true;

            foreach (var instance in this.manager.GetInstances().Where(x => x.Origin.Session == this))
                instance.Abort();

            foreach (var clip in this.clips.ToArray())
                clip.Dispose();
        }
    }

    private static void CheckStream(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        if (!stream.CanRead)
            throw new ArgumentException("The stream must be readable.", nameof(stream));
    }

    private static void CheckSpecs(RawAudioSpecification specs)
    {
        if (specs.SampleRate is < XAUDIO2.XAUDIO2_MIN_SAMPLE_RATE or > XAUDIO2.XAUDIO2_MAX_SAMPLE_RATE)
            throw new ArgumentOutOfRangeException(nameof(specs), specs.SampleRate, "The sample rate is not supported.");

        if (specs.Channels is < 1 or > XAUDIO2.XAUDIO2_MAX_AUDIO_CHANNELS)
            throw new ArgumentOutOfRangeException(nameof(specs), specs.Channels, "The channel count is not supported.");

        if (!Enum.IsDefined(specs.Format))
            throw new ArgumentOutOfRangeException(nameof(specs), specs.Format, "The sample format is not supported.");
    }

    private static void CheckOptions(AudioPlayOptions options)
    {
        AudioInstance.CheckVolume(options.Volume);

        if (!Enum.IsDefined(options.Mixer))
            throw new ArgumentOutOfRangeException(nameof(options), options.Mixer, "The mixer does not exist.");
    }

    private AudioInstance Start(AudioClip? clip, string sourceName, AudioPlayOptions options, Func<IAudioFeed> createFeed)
    {
        lock (this.sync)
        {
            ObjectDisposedException.ThrowIf(this.isDisposed, this);

            var origin = new AudioOrigin(this, clip, this.workingPluginId, this.ownerName, sourceName);
            return this.manager.Play(origin, createFeed(), options);
        }
    }

    private IAudioClip OpenFile(string path, AudioLoadMode loadMode, CancellationToken cancellationToken)
    {
        using var decoder = AudioDecoder.Open(path);
        var name = Path.GetFileName(path);

        if (loadMode == AudioLoadMode.Memory)
            return this.AddClip(name, AudioLoader.Decode(decoder, cancellationToken));

        var specs = decoder.Specs;
        return this.AddClip(new(this, name, specs.SampleRate, decoder.FrameCount, CreateFeed));

        IAudioFeed CreateFeed(AudioLoop? loop)
        {
            if (loop != null)
                throw new ArgumentException("Clips decoded during playback cannot loop.", nameof(loop));

            return PipeFeed.FromFile(path, specs);
        }
    }

    private async Task<IAudioClip> LoadAsync(string name, Stream stream, StreamOwnership ownership, Task<AudioBuffer> load)
    {
        try
        {
            return this.AddClip(name, await load);
        }
        finally
        {
            if (ownership == StreamOwnership.Dispose)
                await stream.DisposeAsync();
        }
    }

    private AudioClip AddClip(string name, AudioBuffer buffer) =>
        this.AddClip(new(this, name, buffer.SampleRate, buffer.FrameCount, loop => new MemoryFeed(buffer, loop)));

    private AudioClip AddClip(AudioClip clip)
    {
        lock (this.sync)
        {
            ObjectDisposedException.ThrowIf(this.isDisposed, this);
            this.clips.Add(clip);
        }

        return clip;
    }
}
