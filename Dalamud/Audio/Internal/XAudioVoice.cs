using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;

namespace Dalamud.Audio.Internal;

/// <summary>
/// An XAudio2 source voice. HAS to be called from the same thread as the engine and always from that one.
/// </summary>
internal sealed unsafe class XAudioVoice : IDisposable
{
    private readonly int channels;
    private readonly Queue<float[]> queuedSamples = [];

    private IXAudio2SourceVoice* voice;
    private float volume = 1;

    /// <summary>
    /// Initializes a new instance of the <see cref="XAudioVoice"/> class.
    /// </summary>
    /// <param name="voice">The voice to take ownership of.</param>
    /// <param name="channels">The number of channels.</param>
    public XAudioVoice(IXAudio2SourceVoice* voice, int channels)
    {
        this.voice = voice;
        this.channels = channels;
    }

    /// <summary>
    /// Gets the samples that were playing when the state was last read, might be empty if nothing was playing.
    /// </summary>
    public float[] CurrentSamples => this.queuedSamples.TryPeek(out var samples) ? samples : [];

    /// <summary>
    /// Gets the current state.
    /// </summary>
    /// <returns>The state.</returns>
    public VoiceState GetState()
    {
        XAUDIO2_VOICE_STATE state;
        this.voice->GetState(&state, 0);

        while (this.queuedSamples.Count > state.BuffersQueued)
            this.queuedSamples.Dequeue();

        return new((int)state.BuffersQueued, (long)state.SamplesPlayed);
    }

    /// <summary>
    /// Queues samples.
    /// </summary>
    /// <param name="samples">The interleaved samples, in a pinned array.</param>
    /// <param name="frameCount">The number of frames to play.</param>
    /// <param name="loop">The region to loop.</param>
    public void Submit(float[] samples, int frameCount, LoopRegion? loop = null)
    {
        var buffer = new XAUDIO2_BUFFER
        {
            AudioBytes = (uint)((long)frameCount * this.channels * sizeof(float)),
            pAudioData = (byte*)Unsafe.AsPointer(ref MemoryMarshal.GetArrayDataReference(samples)),
        };

        if (loop is { } region)
        {
            buffer.LoopBegin = (uint)region.Start;
            buffer.LoopLength = (uint)region.Length;
            buffer.LoopCount = region.Repeats == LoopRegion.Endless ? XAUDIO2.XAUDIO2_LOOP_INFINITE : (uint)region.Repeats;
        }

        ThrowOnError(this.voice->SubmitSourceBuffer(&buffer, null));
        this.queuedSamples.Enqueue(samples);
    }

    /// <summary>
    /// Starts or resumes playback.
    /// </summary>
    public void Start() => ThrowOnError(this.voice->Start(0, XAUDIO2.XAUDIO2_COMMIT_NOW));

    /// <summary>
    /// Pauses playback.
    /// </summary>
    public void Pause() => ThrowOnError(this.voice->Stop(0, XAUDIO2.XAUDIO2_COMMIT_NOW));

    /// <summary>
    /// Leaves the current loop at its end.
    /// </summary>
    public void ExitLoop() => ThrowOnError(this.voice->ExitLoop(XAUDIO2.XAUDIO2_COMMIT_NOW));

    /// <summary>
    /// Sets the volume.
    /// </summary>
    /// <param name="value">The volume scalar.</param>
    public void SetVolume(float value)
    {
        if (this.volume == value)
            return;

        ThrowOnError(this.voice->SetVolume(value, XAUDIO2.XAUDIO2_COMMIT_NOW));
        this.volume = value;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (this.voice == null)
            return;

        this.voice->DestroyVoice();
        this.voice = null;
        this.queuedSamples.Clear();
    }

    private static void ThrowOnError(HRESULT result) => Marshal.ThrowExceptionForHR(result);
}
