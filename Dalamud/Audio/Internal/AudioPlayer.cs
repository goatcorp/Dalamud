using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Threading;

using Dalamud.Logging.Internal;

namespace Dalamud.Audio.Internal;

/// <summary>
/// Implementation for playback and the main audio engine.
/// </summary>
internal sealed class AudioPlayer : IDisposable
{
    private static readonly ModuleLog Log = ModuleLog.Create<AudioPlayer>();

    private static readonly TimeSpan TickInterval = TimeSpan.FromMilliseconds(10);
    private static readonly TimeSpan MaxTickDelta = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan EngineIdleTimeout = TimeSpan.FromSeconds(10);

    private readonly Func<AudioInstance, float> getVolume;
    private readonly Action<AudioInstance> onEnded;

    private readonly Lock instancesLock = new();
    private readonly List<AudioInstance> instances = [];
    private readonly AutoResetEvent wakeEvent = new(false);

    private Thread? thread;
    private XAudioEngine? engine;
    private bool hasLoggedFailure;
    private volatile bool isDisposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="AudioPlayer"/> class.
    /// </summary>
    /// <param name="getVolume">Called from the playback thread to get the volume set by the user.</param>
    /// <param name="onEnded">Called from the playback thread when an instance has ended.</param>
    public AudioPlayer(Func<AudioInstance, float> getVolume, Action<AudioInstance> onEnded)
    {
        this.getVolume = getVolume;
        this.onEnded = onEnded;
    }

    /// <summary>
    /// Wake up the playback thread to apply changes.
    /// </summary>
    public void Wake()
    {
        if (!this.isDisposed)
            this.wakeEvent.Set();
    }

    /// <summary>
    /// Starts playing an instance.
    /// Start the playback thread if necessary.
    /// </summary>
    /// <param name="instance">The instance to play.</param>
    public void Add(AudioInstance instance)
    {
        lock (this.instancesLock)
        {
            ObjectDisposedException.ThrowIf(this.isDisposed, this);

            this.instances.Add(instance);

            if (this.thread == null)
            {
                this.thread = new(this.Run) { Name = "Dalamud Audio", IsBackground = true, Priority = ThreadPriority.AboveNormal };
                this.thread.Start();
            }
        }

        this.Wake();
    }

    /// <summary>
    /// Gets all instances that have not ended.
    /// </summary>
    /// <returns>The instances.</returns>
    public AudioInstance[] GetInstances()
    {
        lock (this.instancesLock)
            return [.. this.instances];
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (this.instancesLock)
        {
            if (this.isDisposed)
                return;

            this.isDisposed = true;
        }

        this.wakeEvent.Set();
        this.thread?.Join();
    }

    private void Run()
    {
        var clock = Stopwatch.StartNew();

        while (!this.isDisposed)
        {
            var active = this.GetInstances();
            if (active.Length == 0)
            {
                this.WaitIdle();
                clock.Restart();
                continue;
            }

            var delta = clock.Elapsed;
            clock.Restart();

            this.Tick(active, delta < MaxTickDelta ? delta : MaxTickDelta);
            this.wakeEvent.WaitOne(TickInterval);
        }

        this.EndAll();
        this.CloseEngine();
    }

    private void WaitIdle()
    {
        var timeout = this.engine == null ? Timeout.InfiniteTimeSpan : EngineIdleTimeout;

        if (!this.wakeEvent.WaitOne(timeout))
            this.CloseEngine();
    }

    private void Tick(AudioInstance[] active, TimeSpan delta)
    {
        if (!this.TryOpenEngine(out var openEngine))
        {
            this.EndAll();
            return;
        }

        foreach (var instance in active)
        {
            var status = this.Update(instance, openEngine, delta);

            if (status == InstanceStatus.Ended)
                this.End(instance);

            if (status == InstanceStatus.Stalled)
            {
                Log.Warning("The output device stopped responding");
                this.EndAll();
                this.CloseEngine();
                return;
            }
        }
    }

    private InstanceStatus Update(AudioInstance instance, XAudioEngine openEngine, TimeSpan delta)
    {
        try
        {
            return instance.Update(openEngine, delta, this.getVolume(instance));
        }
        catch (Exception e)
        {
            Log.Error(e, "Could not play {Source} for {Owner}", instance.Origin.SourceName, instance.Origin.OwnerName);
            return InstanceStatus.Ended;
        }
    }

    private bool TryOpenEngine([NotNullWhen(true)] out XAudioEngine? openEngine)
    {
        try
        {
            openEngine = this.engine ??= new();
            this.hasLoggedFailure = false;
            return true;
        }
        catch (Exception e)
        {
            if (!this.hasLoggedFailure)
                Log.Error(e, "Could not open the default output device");

            this.hasLoggedFailure = true;
            openEngine = null;
            return false;
        }
    }

    private void CloseEngine()
    {
        this.engine?.Dispose();
        this.engine = null;
    }

    private void EndAll()
    {
        foreach (var instance in this.GetInstances())
            this.End(instance);
    }

    private void End(AudioInstance instance)
    {
        instance.Release();

        lock (this.instancesLock)
            this.instances.Remove(instance);

        this.onEnded(instance);
    }
}
