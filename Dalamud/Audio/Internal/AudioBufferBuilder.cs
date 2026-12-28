using TerraFX.Interop.DirectX;

namespace Dalamud.Audio.Internal;

/// <summary>
/// Collects raw samples into a buffer.
/// </summary>
internal sealed class AudioBufferBuilder
{
    private const long MaxSamples = XAUDIO2.XAUDIO2_MAX_BUFFER_BYTES / sizeof(float);

    private readonly RawAudioSpecification specs;
    private readonly int sampleSize;

    private float[] samples;
    private int count;

    /// <summary>
    /// Initializes a new instance of the <see cref="AudioBufferBuilder"/> class.
    /// </summary>
    /// <param name="specs">The specifications of the samples to append.</param>
    /// <param name="expectedFrames">The expected number of frames.</param>
    public AudioBufferBuilder(RawAudioSpecification specs, long expectedFrames)
    {
        this.specs = specs;
        this.sampleSize = SampleConverter.GetSampleSize(specs.Format);

        var capacity = Math.Clamp(expectedFrames * specs.Channels, specs.SampleRate, MaxSamples);
        this.samples = GC.AllocateUninitializedArray<float>((int)capacity, true);
    }

    /// <summary>
    /// Appends raw samples.
    /// </summary>
    /// <param name="data">The raw samples.</param>
    public void Append(ReadOnlySpan<byte> data)
    {
        var added = data.Length / this.sampleSize;
        this.Reserve((long)this.count + added);

        SampleConverter.ToFloat(data, this.specs.Format, this.samples.AsSpan(this.count, added));
        this.count += added;
    }

    /// <summary>
    /// Creates the buffer.
    /// </summary>
    /// <returns>The buffer.</returns>
    /// <exception cref="InvalidOperationException">No complete frame was appended.</exception>
    public AudioBuffer Build()
    {
        var frameCount = this.count / this.specs.Channels;
        if (frameCount == 0)
            throw new InvalidOperationException("The audio is empty.");

        return new(this.samples, frameCount, this.specs.SampleRate, this.specs.Channels);
    }

    private void Reserve(long required)
    {
        if (required <= this.samples.Length)
            return;

        if (required > MaxSamples)
            throw new NotSupportedException("The audio is too long to be loaded into memory.");

        var capacity = Math.Min(Math.Max(required, this.samples.Length * 2L), MaxSamples);
        var grown = GC.AllocateUninitializedArray<float>((int)capacity, true);

        this.samples.AsSpan(0, this.count).CopyTo(grown);
        this.samples = grown;
    }
}
