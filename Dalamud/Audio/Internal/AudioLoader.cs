using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Dalamud.Audio.Internal;

/// <summary>
/// Loads audio into memory.
/// </summary>
internal static class AudioLoader
{
    private const int FramesPerRead = 16384;

    /// <summary>
    /// Decodes a file to its end.
    /// </summary>
    /// <param name="decoder">The decoder to read from.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The decoded audio.</returns>
    public static AudioBuffer Decode(AudioDecoder decoder, CancellationToken cancellationToken)
    {
        var builder = new AudioBufferBuilder(decoder.Specs, decoder.FrameCount);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var samples = decoder.Read();
            if (samples.IsEmpty)
                return builder.Build();

            builder.Append(samples.Span);
        }
    }

    /// <summary>
    /// Decodes a stream containing an audio file.
    /// </summary>
    /// <param name="stream">The stream to read from.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The decoded audio.</returns>
    public static async Task<AudioBuffer> DecodeAsync(Stream stream, CancellationToken cancellationToken)
    {
        var file = new MemoryStream();
        await stream.CopyToAsync(file, cancellationToken);
        file.Position = 0;

        using var decoder = AudioDecoder.Open(file);
        return Decode(decoder, cancellationToken);
    }

    /// <summary>
    /// Reads a stream containing raw samples.
    /// </summary>
    /// <param name="stream">The stream to read from.</param>
    /// <param name="specs">The specifications of the samples.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The audio.</returns>
    public static async Task<AudioBuffer> ReadRawAsync(Stream stream, RawAudioSpecification specs, CancellationToken cancellationToken)
    {
        var frameSize = SampleConverter.GetFrameSize(specs);
        var expectedFrames = stream.CanSeek ? (stream.Length - stream.Position) / frameSize : 0;

        var builder = new AudioBufferBuilder(specs, expectedFrames);
        var buffer = new byte[FramesPerRead * frameSize];

        while (true)
        {
            var read = await stream.ReadAtLeastAsync(buffer, buffer.Length, false, cancellationToken);
            builder.Append(buffer.AsSpan(0, read));

            if (read < buffer.Length)
                return builder.Build();
        }
    }
}
