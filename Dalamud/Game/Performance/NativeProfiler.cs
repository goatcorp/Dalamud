using System.Collections.Generic;
using System.Diagnostics;

using Dalamud.Hooking;
using Dalamud.Logging.Internal;

using FFXIVClientStructs.FFXIV.Client.System.Framework;

namespace Dalamud.Game.Performance;

/// <summary>
/// This class is responsible for hooking the games RootTask.Execute function handler with the purpose of logging
/// how long each of the games built in native tasks take to help devs identify issues in hooking and native modifications.
/// </summary>
[ServiceManager.EarlyLoadedService]
internal unsafe class NativeProfiler : IInternalDisposableService
{
    private static readonly ModuleLog Log = new("NativeProfiler");
    private static readonly nint GameBaseAddress = Process.GetCurrentProcess().MainModule!.BaseAddress;

    private readonly NativeProfilerAddressResolver addressResolver;
    private readonly Hook<TaskManager.RootTask.Delegates.Execute>? executeTaskHook;

    private readonly Dictionary<nint, string> taskNames;

    [ServiceManager.ServiceConstructor]
    private NativeProfiler(TargetSigScanner sigScanner)
    {
        this.addressResolver = new NativeProfilerAddressResolver();
        this.addressResolver.Setup(sigScanner);

        this.taskNames = new Dictionary<nint, string>
        {
            [this.addressResolver.TaskBegin] = "Begin",
            [this.addressResolver.TaskDraw2DBegin] = "Draw 2D Begin",
            [this.addressResolver.TaskUpdateInputDevice] = "Update Input Device",
            [this.addressResolver.TaskUpdateInputUi] = "Update Input UI",
            [this.addressResolver.TaskInputDeviceApply] = "Input Device Apply",
            [this.addressResolver.TaskUpdateCamera] = "Update Camera",
            [this.addressResolver.TaskUpdateNetwork] = "Update Network",
            [this.addressResolver.TaskIntervalFrameworkBegin] = "Interval Framework Begin",
            [this.addressResolver.TaskIntervalEnd] = "Interval End",
            [this.addressResolver.TaskUpdateGraphicsScene] = "Update Graphics Scene",
            [this.addressResolver.TaskPostUpdateGraphicsScene] = "Post Update Graphics Scene",
            [this.addressResolver.TaskUpdateGraphicsRender] = "Update Graphics Render",
            [this.addressResolver.TaskRenderGraphicsRender] = "Render Graphics Render",
            [this.addressResolver.TaskUpdateHavokAnimation] = "Update Havok Animation",
            [this.addressResolver.TaskUpdateBonePhysics] = "Update Bone Physics",
            [this.addressResolver.TaskUpdateLookAtIk] = "Update Look At InverseKinematics",
            [this.addressResolver.TaskOnNeededWorldMatrixOfCurrentFrame] = "On Needed World Matrix Of Current Frame",
            [this.addressResolver.TaskLayoutWorld] = "Layout World",
            [this.addressResolver.TaskHousingEvent] = "Housing Event",
            [this.addressResolver.TaskResourceManager] = "Resource Manager",
            [this.addressResolver.TaskUpdateGame] = "Update Game",
        };

        if (this.addressResolver.RootTaskExecute == nint.Zero)
        {
            return;
        }

        this.executeTaskHook = Hook<TaskManager.RootTask.Delegates.Execute>.FromAddress(this.addressResolver.RootTaskExecute, this.ExecuteTaskDetour);
        this.executeTaskHook.Enable();
    }

    /// <summary>
    /// Gets the stats history for the NativeProfiler.
    /// </summary>
    public static Dictionary<string, List<double>> StatsHistory { get; } = [];

    /// <summary>
    /// Gets or sets a value indicating whether the native profiler is enabled.
    /// </summary>
    internal bool IsEnabled
    {
        get => this.executeTaskHook?.IsEnabled ?? false;
        set
        {
            if (this.executeTaskHook is null)
            {
                return;
            }

            if (value)
            {
                if (!this.executeTaskHook.IsEnabled)
                {
                    this.executeTaskHook.Enable();
                }
            }
            else
            {
                if (this.executeTaskHook.IsEnabled)
                {
                    this.executeTaskHook.Disable();
                }
            }
        }
    }

    /// <inheritdoc/>
    void IInternalDisposableService.DisposeService()
    {
        this.executeTaskHook?.Dispose();
    }

    private static void AddToStats(string key, double ms)
    {
        if (!StatsHistory.ContainsKey(key))
            StatsHistory.Add(key, []);

        StatsHistory[key].Add(ms);

        if (StatsHistory[key].Count > 1000)
        {
            StatsHistory[key].RemoveRange(0, StatsHistory[key].Count - 1000);
        }
    }

    private void ExecuteTaskDetour(TaskManager.RootTask* thisPtr, void* userData)
    {
        var startTimestamp = Stopwatch.GetTimestamp();

        try
        {
            this.executeTaskHook!.Original(thisPtr, userData);
        }
        finally
        {
            try
            {
                var taskName = this.GetTaskName(thisPtr);

                if (taskName is not null)
                {
                    var elapsedMicroseconds = Stopwatch.GetElapsedTime(startTimestamp).TotalMicroseconds;
                    AddToStats(taskName, elapsedMicroseconds / 1000.0f);
                }
            }
            catch (Exception e)
            {
                Log.Error(e, "Exception when logging ExecuteTaskDetour.");
            }
        }
    }

    private string? GetTaskName(TaskManager.RootTask* task)
    {
        if (task is null)
        {
            return null;
        }

        if (task->Next is not null)
        {
            return this.GetTaskName((nint)task->Next->Func);
        }

        return null;
    }

    private string? GetTaskName(nint functionAddress)
    {
        if (functionAddress == nint.Zero) return null;

        if (this.taskNames.TryGetValue(functionAddress, out var taskName)) return taskName;

        var relativeAddress = functionAddress - GameBaseAddress;
        return $"Other 0x{relativeAddress}";
    }
}
