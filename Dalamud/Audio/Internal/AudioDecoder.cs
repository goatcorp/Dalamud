using System.IO;
using System.Runtime.InteropServices;

using Dalamud.Utility.TerraFxCom;

using TerraFX.Interop.Windows;

using static TerraFX.Interop.Windows.Windows;

namespace Dalamud.Audio.Internal;

/// <summary>
/// Decodes audio files using Windows apis.
/// </summary>
internal sealed unsafe class AudioDecoder : IDisposable
{
    private const uint AudioStream = unchecked((uint)MF.MF_SOURCE_READER_FIRST_AUDIO_STREAM);
    private const uint AllStreams = unchecked((uint)MF.MF_SOURCE_READER_ALL_STREAMS);
    private const uint MediaSource = unchecked((uint)MF.MF_SOURCE_READER_MEDIASOURCE);

    private ComPtr<IMFSourceReader> reader;
    private byte[] buffer = [];
    private bool isDisposed;

    private AudioDecoder(string? path, MemoryStream? stream)
    {
        ThrowOnError(MFStartup(MF.MF_VERSION, MFSTARTUP_LITE));

        try
        {
            if (path != null)
                this.OpenFile(path);
            else
                this.OpenStream(stream!);

            this.SelectFormat();
            this.Specs = this.ReadSpecs();
            this.FrameCount = this.ReadFrameCount();
        }
        catch (Exception e)
        {
            this.Dispose();

            if (e is IOException)
                throw;

            throw new InvalidDataException("The audio could not be decoded. It may be corrupt or in an unsupported format.", e);
        }
    }

    /// <summary>
    /// Gets the specifications of the decoded samples.
    /// </summary>
    public RawAudioSpecification Specs { get; }

    /// <summary>
    /// Gets the number of frames estimated from the duration in the file.
    /// </summary>
    public long FrameCount { get; }

    /// <summary>
    /// Opens a file.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <returns>The decoder.</returns>
    public static AudioDecoder Open(string path) => new(path, null);

    /// <summary>
    /// Opens a file in memory.
    /// </summary>
    /// <param name="stream">The file, owned by the decoder.</param>
    /// <returns>The decoder.</returns>
    public static AudioDecoder Open(MemoryStream stream) => new(null, stream);

    /// <summary>
    /// Decodes the next samples.
    /// </summary>
    /// <returns>Span of samples which will be valid until the next call and empty at the end of the file.</returns>
    public ReadOnlyMemory<byte> Read()
    {
        while (true)
        {
            using var sample = default(ComPtr<IMFSample>);
            uint flags;
            ThrowOnError(this.reader.Get()->ReadSample(AudioStream, 0, null, &flags, null, sample.GetAddressOf()));

            if (HasFlag(flags, MF_SOURCE_READER_FLAG.MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED) && this.ReadSpecs() != this.Specs)
                throw new InvalidDataException("The audio format changes during playback, which we don't support yet.");

            if (sample.Get() != null)
            {
                var length = this.CopySample(sample);
                if (length > 0)
                    return this.buffer.AsMemory(0, length);
            }

            if (HasFlag(flags, MF_SOURCE_READER_FLAG.MF_SOURCE_READERF_ENDOFSTREAM))
                return default;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (this.isDisposed)
            return;

        this.isDisposed = true;
        this.reader.Dispose();
        MFShutdown();
    }

    private static bool HasFlag(uint flags, MF_SOURCE_READER_FLAG flag) => (flags & (uint)flag) != 0;

    private static void ThrowOnError(HRESULT result) => Marshal.ThrowExceptionForHR(result);

    private static uint GetUInt32(IMFMediaType* type, in Guid key)
    {
        uint value;
        fixed (Guid* keyPtr = &key)
            ThrowOnError(type->GetUINT32(keyPtr, &value));
        return value;
    }

    private static void SetGuid(IMFMediaType* type, in Guid key, in Guid value)
    {
        fixed (Guid* keyPtr = &key, valuePtr = &value)
            ThrowOnError(type->SetGUID(keyPtr, valuePtr));
    }

    private void OpenFile(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("The audio file does not exist.", path);

        fixed (char* pathPtr = path)
            ThrowOnError(MFCreateSourceReaderFromURL(pathPtr, null, this.reader.GetAddressOf()));
    }

    private void OpenStream(MemoryStream stream)
    {
        using var comStream = ManagedIStream.Create(stream);
        using var byteStream = default(ComPtr<IMFByteStream>);

        ThrowOnError(MFCreateMFByteStreamOnStream(comStream, byteStream.GetAddressOf()));
        ThrowOnError(MFCreateSourceReaderFromByteStream(byteStream, null, this.reader.GetAddressOf()));
    }

    private void SelectFormat()
    {
        ThrowOnError(this.reader.Get()->SetStreamSelection(AllStreams, false));
        ThrowOnError(this.reader.Get()->SetStreamSelection(AudioStream, true));

        if (this.TrySetFormat(MFAudioFormat.MFAudioFormat_Float).SUCCEEDED)
            return;

        ThrowOnError(this.TrySetFormat(MFAudioFormat.MFAudioFormat_PCM));
    }

    private HRESULT TrySetFormat(in Guid subtype)
    {
        using var type = default(ComPtr<IMFMediaType>);
        ThrowOnError(MFCreateMediaType(type.GetAddressOf()));

        SetGuid(type, MF.MF_MT_MAJOR_TYPE, MFMediaType_Audio);
        SetGuid(type, MF.MF_MT_SUBTYPE, subtype);

        return this.reader.Get()->SetCurrentMediaType(AudioStream, null, type);
    }

    private RawAudioSpecification ReadSpecs()
    {
        using var type = default(ComPtr<IMFMediaType>);
        ThrowOnError(this.reader.Get()->GetCurrentMediaType(AudioStream, type.GetAddressOf()));

        Guid subtype;
        fixed (Guid* subtypeKey = &MF.MF_MT_SUBTYPE)
            ThrowOnError(type.Get()->GetGUID(subtypeKey, &subtype));

        var sampleRate = GetUInt32(type, MF.MF_MT_AUDIO_SAMPLES_PER_SECOND);
        var channels = GetUInt32(type, MF.MF_MT_AUDIO_NUM_CHANNELS);
        var sampleBits = GetUInt32(type, MF.MF_MT_AUDIO_BITS_PER_SAMPLE);

        var format = sampleBits switch
        {
            32 when subtype == MFAudioFormat.MFAudioFormat_Float => SampleFormat.Float32,
            8 => SampleFormat.Pcm8,
            16 => SampleFormat.Pcm16,
            24 => SampleFormat.Pcm24,
            32 => SampleFormat.Pcm32,
            _ => throw new NotSupportedException($"{sampleBits}-bit samples are not supported."),
        };

        return new((int)sampleRate, (int)channels, format);
    }

    private long ReadFrameCount()
    {
        PROPVARIANT duration;
        fixed (Guid* durationKey = &MF.MF_PD_DURATION)
        {
            if (this.reader.Get()->GetPresentationAttribute(MediaSource, durationKey, &duration).FAILED)
                return 0;
        }

        return (long)Math.Round(TimeSpan.FromTicks((long)duration.uhVal.QuadPart).TotalSeconds * this.Specs.SampleRate);
    }

    private int CopySample(IMFSample* sample)
    {
        using var media = default(ComPtr<IMFMediaBuffer>);
        ThrowOnError(sample->ConvertToContiguousBuffer(media.GetAddressOf()));

        byte* data;
        uint length;
        ThrowOnError(media.Get()->Lock(&data, null, &length));

        try
        {
            if (this.buffer.Length < length)
                this.buffer = new byte[length];

            new ReadOnlySpan<byte>(data, (int)length).CopyTo(this.buffer);
            return (int)length;
        }
        finally
        {
            media.Get()->Unlock();
        }
    }
}
