using System.Runtime.InteropServices;

using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;

using static TerraFX.Interop.DirectX.DirectX;

namespace Dalamud.Audio.Internal;

/// <summary>
/// An XAudio2 engine playing to the default output device. HAS to only be called from a single thread.
/// </summary>
internal sealed unsafe class XAudioEngine : IDisposable
{
    private ComPtr<IXAudio2> engine;
    private IXAudio2MasteringVoice* masteringVoice;

    /// <summary>
    /// Initializes a new instance of the <see cref="XAudioEngine"/> class.
    /// </summary>
    public XAudioEngine()
    {
        try
        {
            ThrowOnError(XAudio2Create(this.engine.GetAddressOf(), 0, XAUDIO2.XAUDIO2_DEFAULT_PROCESSOR));

            fixed (IXAudio2MasteringVoice** voice = &this.masteringVoice)
            {
                ThrowOnError(
                    this.engine.Get()->CreateMasteringVoice(
                        voice,
                        XAUDIO2.XAUDIO2_DEFAULT_CHANNELS,
                        XAUDIO2.XAUDIO2_DEFAULT_SAMPLERATE,
                        0,
                        null,
                        null,
                        AUDIO_STREAM_CATEGORY.AudioCategory_GameEffects));
            }
        }
        catch
        {
            this.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Creates a voice playing interleaved float samples. All the voices have to be disposed before the engine is disposed.
    /// </summary>
    /// <param name="sampleRate">The number of frames per second.</param>
    /// <param name="channels">The number of channels.</param>
    /// <returns>The voice.</returns>
    public XAudioVoice CreateVoice(int sampleRate, int channels)
    {
        var frameSize = channels * sizeof(float);
        var format = new WAVEFORMATEX
        {
            wFormatTag = WAVE.WAVE_FORMAT_IEEE_FLOAT,
            nChannels = (ushort)channels,
            nSamplesPerSec = (uint)sampleRate,
            nAvgBytesPerSec = (uint)(sampleRate * frameSize),
            nBlockAlign = (ushort)frameSize,
            wBitsPerSample = sizeof(float) * 8,
        };

        IXAudio2SourceVoice* voice;
        ThrowOnError(this.engine.Get()->CreateSourceVoice(&voice, &format, 0, 1, null, null, null));

        return new(voice, channels);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (this.masteringVoice != null)
            this.masteringVoice->DestroyVoice();

        this.masteringVoice = null;
        this.engine.Dispose();
    }

    private static void ThrowOnError(HRESULT result) => Marshal.ThrowExceptionForHR(result);
}
