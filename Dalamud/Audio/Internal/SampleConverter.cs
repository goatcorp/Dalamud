using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Dalamud.Audio.Internal;

/// <summary>
/// Converts raw audio samples to floats.
/// </summary>
internal static class SampleConverter
{
    private const int Pcm24Size = 3;
    private const int Pcm8Midpoint = 1 << 7;
    private const float Pcm8Scale = 1f / (1 << 7);
    private const float Pcm16Scale = 1f / (1 << 15);
    private const float Pcm32Scale = 1f / (1u << 31);

    /// <summary>
    /// Gets the size of a single sample.
    /// </summary>
    /// <param name="format">The sample format.</param>
    /// <returns>The size in bytes.</returns>
    public static int GetSampleSize(SampleFormat format) => format switch
    {
        SampleFormat.Pcm8 => sizeof(byte),
        SampleFormat.Pcm16 => sizeof(short),
        SampleFormat.Pcm24 => Pcm24Size,
        SampleFormat.Pcm32 => sizeof(int),
        SampleFormat.Float32 => sizeof(float),
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, null),
    };

    /// <summary>
    /// Gets the size of a frame.
    /// </summary>
    /// <param name="specs">The sample specifications.</param>
    /// <returns>The size in bytes.</returns>
    public static int GetFrameSize(RawAudioSpecification specs) => GetSampleSize(specs.Format) * specs.Channels;

    /// <summary>
    /// Converts samples to floats.
    /// </summary>
    /// <param name="source">The raw samples.</param>
    /// <param name="format">The format of the raw samples.</param>
    /// <param name="target">The converted samples.</param>
    public static void ToFloat(ReadOnlySpan<byte> source, SampleFormat format, Span<float> target)
    {
        switch (format)
        {
            case SampleFormat.Pcm8:
                for (var i = 0; i < target.Length; i++)
                    target[i] = (source[i] - Pcm8Midpoint) * Pcm8Scale;
                break;

            case SampleFormat.Pcm16:
                var shorts = MemoryMarshal.Cast<byte, short>(source);
                for (var i = 0; i < target.Length; i++)
                    target[i] = shorts[i] * Pcm16Scale;
                break;

            case SampleFormat.Pcm24:
                for (var i = 0; i < target.Length; i++)
                    target[i] = ReadPcm24(source.Slice(i * Pcm24Size, Pcm24Size)) * Pcm32Scale;
                break;

            case SampleFormat.Pcm32:
                var ints = MemoryMarshal.Cast<byte, int>(source);
                for (var i = 0; i < target.Length; i++)
                    target[i] = ints[i] * Pcm32Scale;
                break;

            case SampleFormat.Float32:
                MemoryMarshal.Cast<byte, float>(source)[..target.Length].CopyTo(target);
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(format), format, null);
        }
    }

    private static int ReadPcm24(ReadOnlySpan<byte> sample) =>
        (sample[2] << 24) | (BinaryPrimitives.ReadUInt16LittleEndian(sample) << 8);
}
