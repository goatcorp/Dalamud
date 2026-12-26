using System.Buffers;
using System.IO;
using System.IO.Pipelines;
using System.Threading;
using System.Threading.Tasks;

using Dalamud.Logging.Internal;

namespace Dalamud.Audio.Internal;

/// <summary>
/// Plays samples while they are being produced in the background.
/// </summary>
internal sealed class PipeFeed : IAudioFeed
{
    private const int FramesPerRead = 1024;

    private static readonly ModuleLog Log = ModuleLog.Create<PipeFeed>();

    private static readonly TimeSpan BufferDuration = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan QueueDuration = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan ChunkDuration = TimeSpan.FromMilliseconds(40);
    private static readonly TimeSpan RecoveryDuration = TimeSpan.FromMilliseconds(60);

    private readonly RawAudioSpecification specs;
    private readonly int frameSize;
    private readonly Pipe pipe;
    private readonly CancellationTokenSource cancellation = new();
    private readonly byte[] chunk;

    private long framesSubmitted;
    private bool isSourceFinished;
    private volatile float[] currentSamples = [];

    private PipeFeed(RawAudioSpecification specs)
    {
        this.specs = specs;
        this.frameSize = SampleConverter.GetFrameSize(specs);
        this.chunk = new byte[this.ToFrames(ChunkDuration) * this.frameSize];

        var pauseThreshold = this.ToFrames(BufferDuration) * this.frameSize;
        this.pipe = new(new(
            pauseWriterThreshold: pauseThreshold,
            resumeWriterThreshold: pauseThreshold / 2,
            readerScheduler: PipeScheduler.ThreadPool,
            writerScheduler: PipeScheduler.ThreadPool,
            useSynchronizationContext: false));
    }

    /// <inheritdoc/>
    public int SampleRate => this.specs.SampleRate;

    /// <inheritdoc/>
    public int Channels => this.specs.Channels;

    /// <summary>
    /// Plays a file while decoding it during playback.
    /// </summary>
    /// <param name="path">The path of the file.</param>
    /// <param name="specs">The specifications of the decoded samples.</param>
    /// <returns>The feed.</returns>
    public static PipeFeed FromFile(string path, RawAudioSpecification specs)
    {
        var feed = new PipeFeed(specs);
        feed.Run(token => feed.PumpFileAsync(path, token));
        return feed;
    }

    /// <summary>
    /// Plays a stream of raw samples.
    /// </summary>
    /// <param name="stream">The stream to read from.</param>
    /// <param name="specs">The specifications of the samples.</param>
    /// <param name="ownership">What to do with the stream once playback ends.</param>
    /// <returns>The feed.</returns>
    public static PipeFeed FromStream(Stream stream, RawAudioSpecification specs, StreamOwnership ownership)
    {
        var feed = new PipeFeed(specs);
        feed.Run(token => feed.PumpStreamAsync(stream, ownership, token));
        return feed;
    }

    /// <inheritdoc/>
    public FeedStatus Feed(XAudioVoice voice)
    {
        var state = voice.GetState();
        var queueTarget = state.FramesPlayed + this.ToFrames(QueueDuration);
        var minimumFrames = state.BuffersQueued == 0 ? this.ToFrames(RecoveryDuration) : 1;

        while (this.framesSubmitted < queueTarget && !this.isSourceFinished)
        {
            var frameCount = this.TakeChunk(minimumFrames);
            if (frameCount == 0)
                break;

            var samples = GC.AllocateUninitializedArray<float>(frameCount * this.Channels, true);
            SampleConverter.ToFloat(this.chunk, this.specs.Format, samples);

            voice.Submit(samples, frameCount);
            this.framesSubmitted += frameCount;
            minimumFrames = 1;
        }

        this.currentSamples = voice.CurrentSamples;

        return this.isSourceFinished && voice.GetState().BuffersQueued == 0 ? FeedStatus.Finished : FeedStatus.Active;
    }

    /// <inheritdoc/>
    public void ExitLoop(XAudioVoice voice)
    {
    }

    /// <inheritdoc/>
    public long GetPosition(long framesPlayed) => framesPlayed;

    /// <inheritdoc/>
    public ReadOnlySpan<float> GetSamples(long position) => this.currentSamples;

    /// <inheritdoc/>
    public void Dispose()
    {
        this.cancellation.Cancel();
        this.pipe.Reader.Complete();
    }

    private int ToFrames(TimeSpan duration) => (int)Math.Ceiling(duration.TotalSeconds * this.specs.SampleRate);

    private int TakeChunk(int minimumFrames)
    {
        if (!this.pipe.Reader.TryRead(out var result))
            return 0;

        var available = result.Buffer.Length / this.frameSize;
        this.isSourceFinished = result.IsCompleted && available == 0;

        if (available == 0 || (available < minimumFrames && !result.IsCompleted))
        {
            this.pipe.Reader.AdvanceTo(result.Buffer.Start, result.Buffer.End);
            return 0;
        }

        var frameCount = (int)Math.Min(available, this.chunk.Length / this.frameSize);
        var taken = result.Buffer.Slice(0, frameCount * this.frameSize);

        taken.CopyTo(this.chunk);
        this.pipe.Reader.AdvanceTo(taken.End);

        return frameCount;
    }

    private void Run(Func<CancellationToken, Task> pump)
    {
        var token = this.cancellation.Token;

        Task.Run(async () =>
        {
            try
            {
                await pump(token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception e)
            {
                Log.Error(e, "Audio source failed");
            }
            finally
            {
                await this.pipe.Writer.CompleteAsync();
            }
        });
    }

    private async Task PumpFileAsync(string path, CancellationToken token)
    {
        using var decoder = AudioDecoder.Open(path);

        while (true)
        {
            var samples = decoder.Read();
            if (samples.IsEmpty)
                return;

            var result = await this.pipe.Writer.WriteAsync(samples, token);
            if (result.IsCompleted)
                return;
        }
    }

    private async Task PumpStreamAsync(Stream stream, StreamOwnership ownership, CancellationToken token)
    {
        try
        {
            var buffer = new byte[FramesPerRead * this.frameSize];

            while (true)
            {
                var read = await stream.ReadAsync(buffer, token).AsTask().WaitAsync(token);
                if (read == 0)
                    return;

                var result = await this.pipe.Writer.WriteAsync(buffer.AsMemory(0, read), token);
                if (result.IsCompleted)
                    return;
            }
        }
        finally
        {
            if (ownership == StreamOwnership.Dispose)
                await stream.DisposeAsync();
        }
    }
}
