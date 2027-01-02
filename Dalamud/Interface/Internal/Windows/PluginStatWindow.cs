using System.Linq;
using System.Numerics;
using System.Reflection;

using Dalamud.Bindings.ImGui;
using Dalamud.Game;
using Dalamud.Game.Performance;
using Dalamud.Hooking.Internal;
using Dalamud.Interface.Components;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.ImGuiNotification.Internal;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Internal;
using Dalamud.Plugin.Internal.Types;
using Dalamud.Utility;

using Serilog;

namespace Dalamud.Interface.Internal.Windows;

/// <summary>
/// This window displays plugin statistics for troubleshooting.
/// </summary>
internal class PluginStatWindow : Window
{
    private readonly NativeProfiler nativeProfiler;

    private bool showDalamudHooks;

    private string drawSearchText = string.Empty;
    private string frameworkSearchText = string.Empty;
    private string hookSearchText = string.Empty;
    private string nativeSearchText = string.Empty;

    /// <summary>
    /// Initializes a new instance of the <see cref="PluginStatWindow"/> class.
    /// </summary>
    /// <param name="nativeProfiler">NativeProfiler service.</param>
    public PluginStatWindow(NativeProfiler nativeProfiler)
        : base("Plugin Statistics###DalamudPluginStatWindow")
    {
        this.nativeProfiler = nativeProfiler;
        this.RespectCloseHotkey = false;

        this.Size = new Vector2(810, 520);
        this.SizeCondition = ImGuiCond.FirstUseEver;
    }

    /// <inheritdoc/>
    public override void Draw()
    {
        using var tabBar = ImRaii.TabBar("Stat Tabs"u8);
        if (!tabBar)
        {
            return;
        }

        this.DrawUiBuilderStatsTab();

        this.DrawFrameworkStatsTab();

        this.DrawNativeStatsTab();

        this.DrawHooksStatsTab();
    }

    private void DrawUiBuilderStatsTab()
    {
        using var tabItem = ImRaii.TabItem("Draw times"u8);
        if (!tabItem)
        {
            return;
        }

        var doStats = UiBuilder.DoStats;

        if (ImGui.Checkbox("Enable Draw Time Tracking"u8, ref doStats))
        {
            UiBuilder.DoStats = doStats;
        }

        if (!doStats)
        {
            return;
        }

        var pluginManager = Service<PluginManager>.Get();

        ImGui.SameLine();
        if (ImGui.Button("Reset"u8))
        {
            foreach (var plugin in pluginManager.InstalledPlugins)
            {
                plugin.DalamudInterface?.LocalUiBuilder.PluginDrawStatistics.Reset();
            }
        }

        var loadedPlugins = pluginManager.InstalledPlugins.Where(plugin => plugin.State == PluginState.Loaded).ToList();

        var pluginStatistics = loadedPlugins.Where(p => p.DalamudInterface is not null)
                                            .Select(p => p.DalamudInterface!.LocalUiBuilder.PluginDrawStatistics)
                                            .ToList();

        var totalLast = pluginStatistics.Sum(plugin => plugin.LastDrawTime);
        float totalAverage = pluginStatistics.Sum(plugin => plugin.AverageDrawTime);

        ImGuiComponents.TextWithLabel("Total Last", $"{totalLast / 10000f:00.0000}ms", "All last draw times added together");
        ImGui.SameLine();
        ImGuiComponents.TextWithLabel("Total Average", $"{totalAverage / 10000f:00.0000}ms", "All average draw times added together");
        ImGui.SameLine();
        ImGuiComponents.TextWithLabel("Collective Average", $"{(loadedPlugins.Count is not 0 ? totalAverage / loadedPlugins.Count / 10000f : 0):00.0000}ms", "Average of all average draw times");

        ImGui.InputTextWithHint("###PluginStatWindow_DrawSearch"u8, "Search"u8, ref this.drawSearchText, 500);

        using var table = ImRaii.Table(
            "##PluginStatsDrawTimes"u8,
            5,
            ImGuiTableFlags.RowBg
            | ImGuiTableFlags.SizingStretchProp
            | ImGuiTableFlags.Sortable
            | ImGuiTableFlags.Resizable
            | ImGuiTableFlags.ScrollY
            | ImGuiTableFlags.Reorderable
            | ImGuiTableFlags.Hideable);

        if (!table)
        {
            return;
        }

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Plugin"u8);
        ImGui.TableSetupColumn("Last"u8, ImGuiTableColumnFlags.NoSort); // Changes too fast to sort
        ImGui.TableSetupColumn("Longest"u8);
        ImGui.TableSetupColumn("Average"u8);
        ImGui.TableSetupColumn("Leaks"u8);
        ImGui.TableHeadersRow();

        var sortSpecs = ImGui.TableGetSortSpecs();
        var loadedPluginsOrdered = sortSpecs.Specs.ColumnIndex switch
        {
            0 => sortSpecs.Specs.SortDirection == ImGuiSortDirection.Ascending
                     ? loadedPlugins.OrderBy(plugin => plugin.Name, StringComparer.OrdinalIgnoreCase)
                     : loadedPlugins.OrderByDescending(plugin => plugin.Name, StringComparer.OrdinalIgnoreCase),
            2 => sortSpecs.Specs.SortDirection == ImGuiSortDirection.Ascending
                     ? loadedPlugins.OrderBy(plugin => plugin.DalamudInterface?.LocalUiBuilder.PluginDrawStatistics.MaxDrawTime ?? 0)
                     : loadedPlugins.OrderByDescending(plugin => plugin.DalamudInterface?.LocalUiBuilder.PluginDrawStatistics.MaxDrawTime ?? 0),
            3 => sortSpecs.Specs.SortDirection == ImGuiSortDirection.Ascending
                     ? loadedPlugins.OrderBy(plugin => plugin.DalamudInterface?.LocalUiBuilder.PluginDrawStatistics.AverageDrawTime ?? 0)
                     : loadedPlugins.OrderByDescending(plugin => plugin.DalamudInterface?.LocalUiBuilder.PluginDrawStatistics.AverageDrawTime ?? 0),
            4 => sortSpecs.Specs.SortDirection == ImGuiSortDirection.Ascending
                     ? loadedPlugins.OrderBy(plugin => plugin.DalamudInterface?.LocalUiBuilder.PluginDrawStatistics.LeakedStacks ?? 0)
                     : loadedPlugins.OrderByDescending(plugin => plugin.DalamudInterface?.LocalUiBuilder.PluginDrawStatistics.LeakedStacks ?? 0),
            _ => loadedPlugins.Order(),
        };

        foreach (var plugin in loadedPluginsOrdered)
        {
            if (!this.drawSearchText.IsNullOrEmpty() && !plugin.Manifest.Name.Contains(this.drawSearchText, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            ImGui.Text(plugin.Manifest.Name);

            if (plugin.DalamudInterface?.LocalUiBuilder.PluginDrawStatistics is not { } stats)
            {
                continue;
            }

            ImGui.TableNextColumn();
            ImGui.Text($"{stats.LastDrawTime / 10000f:F4}ms");

            ImGui.TableNextColumn();
            ImGui.Text($"{stats.MaxDrawTime / 10000f:F4}ms");

            ImGui.TableNextColumn();
            ImGui.Text($"{stats.AverageDrawTime / 10000f:F4}ms");

            ImGui.TableNextColumn();
            ImGui.Text($"{stats.LeakedStacks}");
            if (ImGui.IsItemHovered())
            {
                using var tooltip = ImRaii.Tooltip();
                using (ImRaii.Group())
                {
                    ImGui.Text("Leaked Styles"u8);
                    ImGui.Text("Leaked Colors"u8);
                    ImGui.Text("Leaked Fonts"u8);
                    ImGui.Text("Leaked Disableds"u8);
                }

                ImGui.SameLine();
                using (ImRaii.Group())
                {
                    ImGui.Text($"{stats.LeakedStyles}");
                    ImGui.Text($"{stats.LeakedColors}");
                    ImGui.Text($"{stats.LeakedFonts}");
                    ImGui.Text($"{stats.LeakedDisableds}");
                }
            }
        }
    }

    private void DrawFrameworkStatsTab()
    {
        using var tabItem = ImRaii.TabItem("Framework times"u8);
        if (!tabItem)
        {
            return;
        }

        var doStats = Framework.StatsEnabled;

        if (ImGui.Checkbox("Enable Framework Update Tracking"u8, ref doStats))
        {
            Framework.StatsEnabled = doStats;
        }

        if (!doStats)
        {
            return;
        }

        ImGui.SameLine();
        if (ImGui.Button("Reset"u8))
        {
            Framework.StatsHistory.Clear();
        }

        var statsHistory = Framework.StatsHistory.ToArray();
        var totalLast = statsHistory.Sum(stats => stats.Value.LastOrDefault());
        var totalAverage = statsHistory.Sum(stats => stats.Value.DefaultIfEmpty().Average());

        ImGuiComponents.TextWithLabel("Total Last", $"{totalLast:00.0000}ms", "All last update times added together");
        ImGui.SameLine();
        ImGuiComponents.TextWithLabel("Total Average", $"{totalAverage:00.0000}ms", "All average update times added together");
        ImGui.SameLine();
        ImGuiComponents.TextWithLabel("Collective Average", $"{(statsHistory.Length != 0 ? totalAverage / statsHistory.Length : 0):00.0000}ms", "Average of all average update times");

        ImGui.InputTextWithHint("###PluginStatWindow_FrameworkSearch"u8, "Search"u8, ref this.frameworkSearchText, 500);

        const ImGuiTableFlags tableFlags = ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.Sortable |
                                           ImGuiTableFlags.Resizable | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Reorderable | ImGuiTableFlags.Hideable;

        using var table = ImRaii.Table("##PluginStatsFrameworkTimes"u8, 4, tableFlags);

        if (!table)
        {
            return;
        }

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Method"u8, ImGuiTableColumnFlags.None, 250);
        ImGui.TableSetupColumn("Last"u8, ImGuiTableColumnFlags.NoSort, 50); // Changes too fast to sort
        ImGui.TableSetupColumn("Longest"u8, ImGuiTableColumnFlags.None, 50);
        ImGui.TableSetupColumn("Average"u8, ImGuiTableColumnFlags.None, 50);
        ImGui.TableHeadersRow();

        var sortSpecs = ImGui.TableGetSortSpecs();
        statsHistory = sortSpecs.Specs.ColumnIndex switch
        {
            0 => sortSpecs.Specs.SortDirection == ImGuiSortDirection.Ascending
                     ? statsHistory.OrderBy(handler => handler.Key, StringComparer.OrdinalIgnoreCase).ToArray()
                     : statsHistory.OrderByDescending(handler => handler.Key, StringComparer.OrdinalIgnoreCase).ToArray(),
            2 => sortSpecs.Specs.SortDirection == ImGuiSortDirection.Ascending
                     ? statsHistory.OrderBy(handler => handler.Value.DefaultIfEmpty().Max()).ToArray()
                     : statsHistory.OrderByDescending(handler => handler.Value.DefaultIfEmpty().Max()).ToArray(),
            3 => sortSpecs.Specs.SortDirection == ImGuiSortDirection.Ascending
                     ? statsHistory.OrderBy(handler => handler.Value.DefaultIfEmpty().Average()).ToArray()
                     : statsHistory.OrderByDescending(handler => handler.Value.DefaultIfEmpty().Average()).ToArray(),
            _ => statsHistory,
        };

        foreach (var handlerHistory in statsHistory)
        {
            if (handlerHistory.Value.Count == 0)
            {
                continue;
            }

            if (!this.frameworkSearchText.IsNullOrEmpty() &&
                handlerHistory.Key != null &&
                !handlerHistory.Key.Contains(this.frameworkSearchText, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            ImGui.Text($"{handlerHistory.Key}");

            ImGui.TableNextColumn();
            ImGui.Text($"{handlerHistory.Value.Last():F4}ms");

            ImGui.TableNextColumn();
            ImGui.Text($"{handlerHistory.Value.Max():F4}ms");

            ImGui.TableNextColumn();
            ImGui.Text($"{handlerHistory.Value.Average():F4}ms");
        }
    }

    private void DrawNativeStatsTab()
    {
        using var tabItem = ImRaii.TabItem("Native"u8);
        if (!tabItem)
        {
            return;
        }

        var isProfilerEnabled = this.nativeProfiler.IsEnabled;
        if (ImGui.Checkbox("Enable Native Tracking"u8, ref isProfilerEnabled))
        {
            this.nativeProfiler.IsEnabled = isProfilerEnabled;
        }

        if (!isProfilerEnabled)
        {
            return;
        }

        ImGui.SameLine();
        if (ImGui.Button("Reset"u8))
        {
            NativeProfiler.StatsHistory.Clear();
        }

        var statsHistory = NativeProfiler.StatsHistory.ToArray();
        var totalLast = statsHistory.Sum(stats => stats.Value.LastOrDefault());
        var totalAverage = statsHistory.Sum(stats => stats.Value.DefaultIfEmpty().Average());

        ImGuiComponents.TextWithLabel("Total Last", $"{totalLast:00.0000}ms", "All last update times added together");
        ImGui.SameLine();
        ImGuiComponents.TextWithLabel("Total Average", $"{totalAverage:00.0000}ms", "All average update times added together");
        ImGui.SameLine();
        ImGuiComponents.TextWithLabel("Collective Average", $"{(statsHistory.Length != 0 ? totalAverage / statsHistory.Length : 0):00.0000}ms", "Average of all average update times");

        ImGui.InputTextWithHint("###PluginStatWindow_HookSearch"u8, "Search"u8, ref this.nativeSearchText, 500);

        const ImGuiTableFlags tableFlags = ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.Sortable |
                                           ImGuiTableFlags.Resizable | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Reorderable | ImGuiTableFlags.Hideable;

        using var table = ImRaii.Table("##NativeStats"u8, 4, tableFlags);
        if (!table)
        {
            return;
        }

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Task Name"u8, ImGuiTableColumnFlags.None, 250);
        ImGui.TableSetupColumn("Last"u8, ImGuiTableColumnFlags.NoSort, 50);
        ImGui.TableSetupColumn("Longest"u8, ImGuiTableColumnFlags.None, 50);
        ImGui.TableSetupColumn("Average"u8, ImGuiTableColumnFlags.None, 50);
        ImGui.TableHeadersRow();

        var sortSpecs = ImGui.TableGetSortSpecs();
        statsHistory = sortSpecs.Specs.ColumnIndex switch
        {
            0 => sortSpecs.Specs.SortDirection == ImGuiSortDirection.Ascending
                     ? statsHistory.OrderBy(handler => handler.Key, StringComparer.OrdinalIgnoreCase).ToArray()
                     : statsHistory.OrderByDescending(handler => handler.Key, StringComparer.OrdinalIgnoreCase).ToArray(),
            2 => sortSpecs.Specs.SortDirection == ImGuiSortDirection.Ascending
                     ? statsHistory.OrderBy(handler => handler.Value.DefaultIfEmpty().Max()).ToArray()
                     : statsHistory.OrderByDescending(handler => handler.Value.DefaultIfEmpty().Max()).ToArray(),
            3 => sortSpecs.Specs.SortDirection == ImGuiSortDirection.Ascending
                     ? statsHistory.OrderBy(handler => handler.Value.DefaultIfEmpty().Average()).ToArray()
                     : statsHistory.OrderByDescending(handler => handler.Value.DefaultIfEmpty().Average()).ToArray(),
            _ => statsHistory,
        };

        foreach (var (name, history) in statsHistory)
        {
            if (history.Count is 0)
            {
                continue;
            }

            if (!this.nativeSearchText.IsNullOrEmpty() && name != null && !name.Contains(this.nativeSearchText, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            ImGui.Text(name);

            ImGui.TableNextColumn();
            ImGui.Text($"{history.Last():F4}ms");

            ImGui.TableNextColumn();
            ImGui.Text($"{history.Max():F4}ms");

            ImGui.TableNextColumn();
            ImGui.Text($"{history.Average():F4}ms");
        }
    }

    private void DrawHooksStatsTab()
    {
        using var tabItem = ImRaii.TabItem("Hooks"u8);
        if (!tabItem)
        {
            return;
        }

        ImGui.Checkbox("Show Dalamud Hooks"u8, ref this.showDalamudHooks);

        ImGui.InputTextWithHint("###PluginStatWindow_HookSearch"u8, "Search"u8, ref this.hookSearchText, 500);

        const ImGuiTableFlags tableFlags = ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.Resizable
                                           | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Reorderable | ImGuiTableFlags.Hideable;

        using var table = ImRaii.Table("##PluginStatsHooks"u8, 4, tableFlags);
        if (!table)
        {
            return;
        }

        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Detour Method"u8, ImGuiTableColumnFlags.None, 250);
        ImGui.TableSetupColumn("Address"u8, ImGuiTableColumnFlags.None, 100);
        ImGui.TableSetupColumn("Status"u8, ImGuiTableColumnFlags.None, 40);
        ImGui.TableSetupColumn("Backend"u8, ImGuiTableColumnFlags.None, 40);
        ImGui.TableHeadersRow();

        foreach (var (_, trackedHook) in HookManager.TrackedHooks)
        {
            try
            {
                if (!this.showDalamudHooks && trackedHook.Assembly == Assembly.GetExecutingAssembly())
                    continue;

                if (!this.hookSearchText.IsNullOrEmpty())
                {
                    if ((trackedHook.Delegate.Target is null || !trackedHook.Delegate.Target.ToString()!.Contains(this.hookSearchText, StringComparison.OrdinalIgnoreCase)) &&
                        !trackedHook.Delegate.Method.Name.Contains(this.hookSearchText, StringComparison.OrdinalIgnoreCase) &&
                        (trackedHook.Assembly.GetName().Name is null || !trackedHook.Assembly.GetName().Name!.Contains(this.hookSearchText, StringComparison.OrdinalIgnoreCase)))
                        continue;
                }

                ImGui.TableNextRow();

                ImGui.TableNextColumn();

                ImGui.Text($"{trackedHook.Delegate.Target} :: {trackedHook.Delegate.Method.Name}");
                ImGui.TextDisabled(trackedHook.Assembly.FullName);
                ImGui.TableNextColumn();
                if (!trackedHook.Hook.IsDisposed)
                {
                    if (ImGui.Selectable($"{trackedHook.Hook.Address.ToInt64():X}"))
                    {
                        ImGui.SetClipboardText($"{trackedHook.Hook.Address.ToInt64():X}");
                        Service<NotificationManager>.Get().AddNotification($"{trackedHook.Hook.Address.ToInt64():X}", "Copied to clipboard", NotificationType.Success);
                    }

                    var processMemoryOffset = trackedHook.InProcessMemory;
                    if (processMemoryOffset.HasValue)
                    {
                        if (ImGui.Selectable($"ffxiv_dx11.exe+{processMemoryOffset:X}"))
                        {
                            ImGui.SetClipboardText($"ffxiv_dx11.exe+{processMemoryOffset:X}");
                            Service<NotificationManager>.Get().AddNotification($"ffxiv_dx11.exe+{processMemoryOffset:X}", "Copied to clipboard", NotificationType.Success);
                        }
                    }
                }

                ImGui.TableNextColumn();

                if (trackedHook.Hook.IsDisposed)
                {
                    ImGui.Text("Disposed"u8);
                }
                else
                {
                    ImGui.Text(trackedHook.Hook.IsEnabled ? "Enabled" : "Disabled");
                }

                ImGui.TableNextColumn();

                ImGui.Text(trackedHook.Hook.BackendName);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error drawing hooks in plugin stats");
            }
        }
    }
}
