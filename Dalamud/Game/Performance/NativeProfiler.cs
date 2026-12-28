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

    private readonly Hook<TaskManager.RootTask.Delegates.Execute>? executeTaskHook;

    // Indexes are the priority mapping in the TaskManager.
    private readonly Dictionary<int, string> taskNames = new()
    {
        [0] = "Begin",
        [2] = "Streaming player",
        [3] = "Environment manager",
        [7] = "Update input device",
        [9] = "Input device apply",
        [10] = "File manager",
        [11] = "Schedule management",
        [12] = "BG collision module update",
        [15] = "BG collision module on end of frame",
        [13] = "Update network",
        [14] = "Update input UI",
        [16] = "Update game",
        [17] = "Update camera",
        [18] = "Update graphics scene",
        [19] = "Update Havok animation",
        [20] = "On needed world matrix of current frame",
        [22] = "Update look-at inverse kinematics",
        [25] = "Update bone physics",
        [27] = "Post-update graphics scene",
        [28] = "Update graphics render",
        [30] = "Render graphics render",
        [32] = "Screenshot",
        [33] = "Housing event",
        [34] = "Layout world",
        [35] = "Resource manager",
        [37] = "Interval framework begin",
        [39] = "Interval end",
        [41] = "Draw 2D begin",
    };

    [ServiceManager.ServiceConstructor]
    private NativeProfiler(TargetSigScanner sigScanner)
    {
        var rootTaskExecute = sigScanner.ScanText("40 57 48 83 EC ?? 48 8B 49 ?? 48 8B FA 48 85 C9 74 ?? 48 89 5C 24");
        if (rootTaskExecute == nint.Zero)
        {
            return;
        }

        this.executeTaskHook = Hook<TaskManager.RootTask.Delegates.Execute>.FromAddress(rootTaskExecute, this.ExecuteTaskDetour);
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

    private static nint GetActualFuncAddress(ref TaskManager.RootTask task)
    {
        fixed (TaskManager.RootTask* thisPtr = &task)
        {
            return GetActualFuncAddress(thisPtr);
        }
    }

    private static nint GetActualFuncAddress(TaskManager.RootTask* task)
    {
        if (task->Func is not null)
        {
            return (nint)task->Func;
        }

        if (task->Next is not null)
        {
            if (task->Next->Func is not null)
            {
                return (nint)task->Next->Func;
            }

            if (task->Next->Next is not null)
            {
                if (task->Next->Next->Func is not null)
                {
                    return (nint)task->Next->Next->Func;
                }
            }
        }

        return nint.Zero;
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

        var targetFunc = GetActualFuncAddress(task);
        if (targetFunc == nint.Zero)
        {
            return null;
        }

        var taskSpan = TaskManager.Instance()->TaskListSpan;
        for (var index = 0; index < taskSpan.Length; index++)
        {
            var potentialFunc = GetActualFuncAddress(ref taskSpan[index]);
            if (potentialFunc == targetFunc)
            {
                if (this.taskNames.TryGetValue(index, out var name))
                {
                    return name;
                }

                return $"Other +0x{targetFunc - GameBaseAddress:X}";
            }
        }

        return null;
    }
}
