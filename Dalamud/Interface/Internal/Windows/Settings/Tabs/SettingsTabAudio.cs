using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Numerics;

using CheapLoc;

using Dalamud.Audio.Internal;
using Dalamud.Bindings.ImGui;
using Dalamud.Configuration.Internal;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Components;
using Dalamud.Interface.Internal.DesignSystem;
using Dalamud.Interface.Internal.Windows.PluginInstaller;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Plugin.Internal;
using Dalamud.Plugin.Internal.Types;

namespace Dalamud.Interface.Internal.Windows.Settings.Tabs;

[SuppressMessage("StyleCop.CSharp.DocumentationRules", "SA1600:Elements should be documented", Justification = "Internals")]
internal sealed class SettingsTabAudio : SettingsTab
{
    private const float LevelDecayPerSecond = 1.5f;
    private const float LevelOpacity = 0.5f;

    private const int LevelChannel = 0;
    private const int SliderChannel = 1;
    private const int ChannelCount = 2;

    private readonly Dictionary<Guid, float> levels = [];

    private string pickerSearch = string.Empty;
    private List<PluginAudioPreference> preferences = [];

    public override SettingsEntry[] Entries { get; } = [];

    public override string Title => Loc.Localize("DalamudSettingsAudio", "Sound");

    public override SettingsOpenKind Kind => SettingsOpenKind.Audio;

    public override FontAwesomeIcon Icon => FontAwesomeIcon.VolumeUp;

    public override void OnOpen()
    {
        this.levels.Clear();
        this.Preview();

        base.OnOpen();
    }

    public override void OnClose()
    {
        Service<AudioManager>.Get().LoadPreferences();

        base.OnClose();
    }

    public override void Draw()
    {
        ImGui.TextColoredWrapped(ImGuiColors.DalamudWhite, Loc.Localize("DalamudSettingsAudioHint",
                                                "Here, you can change the volume of plugins or mute them. " +
                                                "This applies on top of the game's sound settings, set up in the System Configuration window."));
        ImGui.TextColoredWrapped(ImGuiColors.DalamudGrey, Loc.Localize("DalamudSettingsAudioDisclaimer",
                                                "Plugins appear here once they play sound using Dalamud. You can also add them yourself."));
        ImGui.TextColoredWrapped(ImGuiColors.DalamudGrey, Loc.Localize("DalamudSettingsAudioDisclaimer2",
                                                                       "Some plugins may play sound via other means, which may not be reflected here."));

        ImGuiHelpers.ScaledDummy(5);

        var rows = this.GetRows();
        if (rows.Count == 0)
            DrawEmptyHint();
        else
            this.DrawRows(rows);

        this.DrawAddButton();

        base.Draw();
    }

    public override void Load()
    {
        this.preferences = Copy(Service<DalamudConfiguration>.Get().PluginAudioPreferences);

        base.Load();
    }

    public override void Save()
    {
        Service<DalamudConfiguration>.Get().PluginAudioPreferences = Copy(this.preferences);
        Service<AudioManager>.Get().LoadPreferences();

        base.Save();
    }

    private static List<PluginAudioPreference> Copy(List<PluginAudioPreference> source) =>
        [.. source.Select(x => new PluginAudioPreference(x.WorkingPluginId) { Volume = x.Volume, IsMuted = x.IsMuted })];

    private static void DrawEmptyHint()
    {
        ImGuiHelpers.ScaledDummy(20);

        using (ImRaii.PushColor(ImGuiCol.Text, ImGuiColors.DalamudGrey))
            ImGuiHelpers.CenteredText(Loc.Localize("DalamudSettingsAudioEmpty", "No plugin has played sound through Dalamud yet."));

        ImGuiHelpers.ScaledDummy(2);
    }

    private static LocalPlugin? FindPlugin(Guid pluginId) =>
        Service<PluginManager>.Get().InstalledPlugins.FirstOrDefault(x => x.EffectiveWorkingPluginId == pluginId);

    private static void DrawPlugin(LocalPlugin? plugin, float height)
    {
        var imageCache = Service<PluginImageCache>.Get();

        var icon = imageCache.DefaultIcon;
        if (plugin != null && imageCache.TryGetIcon(plugin, plugin.Manifest, plugin.IsThirdParty, out var pluginIcon, out _))
            icon = pluginIcon ?? icon;

        var iconPosition = ImGui.GetCursorPos();
        ImGui.Image(icon.Handle, new Vector2(height));

        if (plugin is { IsDev: true })
        {
            ImGui.SetCursorPos(iconPosition);
            using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, 0.7f))
                ImGui.Image(imageCache.DevPluginIcon.Handle, new Vector2(height));
        }

        ImGui.SameLine();
        ImGui.SetCursorPosY(iconPosition.Y + ((height - ImGui.GetTextLineHeight()) / 2));
        ImGui.Text(GetPluginName(plugin));
    }

    private static string GetPluginName(LocalPlugin? plugin)
    {
        if (plugin == null)
            return Loc.Localize("DalamudSettingsAudioUnknownPlugin", "Unknown plugin");

        return plugin.IsDev ? plugin.Name + PluginInstallerWindow.Locs.PluginTitleMod_DevPlugin : plugin.Name;
    }

    private static bool DrawSlider(ref float percent, float level)
    {
        var drawList = ImGui.GetWindowDrawList();
        drawList.ChannelsSplit(ChannelCount);
        drawList.ChannelsSetCurrent(SliderChannel);

        ImGui.SetNextItemWidth(200 * ImGuiHelpers.GlobalScale);

        bool isChanged;
        using (ImRaii.PushColor(ImGuiCol.FrameBg, Vector4.Zero)
                     .Push(ImGuiCol.FrameBgHovered, Vector4.Zero)
                     .Push(ImGuiCol.FrameBgActive, Vector4.Zero))
            isChanged = ImGui.SliderFloat("###volume", ref percent, 0, 100, "%.0f%%", ImGuiSliderFlags.AlwaysClamp);

        drawList.ChannelsSetCurrent(LevelChannel);
        DrawLevel(drawList, level);
        drawList.ChannelsMerge();

        return isChanged;
    }

    private static ImGuiCol GetFrameColor()
    {
        if (ImGui.IsItemActive())
            return ImGuiCol.FrameBgActive;

        return ImGui.IsItemHovered() ? ImGuiCol.FrameBgHovered : ImGuiCol.FrameBg;
    }

    private static void DrawLevel(ImDrawListPtr drawList, float level)
    {
        var rounding = ImGui.GetStyle().FrameRounding;
        var start = ImGui.GetItemRectMin();
        var end = ImGui.GetItemRectMax();

        drawList.AddRectFilled(start, end, ImGui.GetColorU32(GetFrameColor()), rounding);

        if (level <= 0)
            return;

        var levelColor = ImGuiColors.HealerGreen with { W = LevelOpacity };
        end.X = start.X + ((end.X - start.X) * level);
        drawList.AddRectFilled(start, end, ImGui.GetColorU32(levelColor), rounding);
    }

    private List<Row> GetRows()
    {
        var saved = this.preferences.Select(x => new Row(x, FindPlugin(x.WorkingPluginId)));
        var active = Service<AudioManager>.Get().GetActivePlugins()
                                          .Where(x => !this.HasPreference(x))
                                          .Select(x => new Row(new(x), FindPlugin(x)))
                                          .Where(x => x.Plugin != null);

        return [.. saved.Concat(active).OrderBy(x => GetPluginName(x.Plugin)).ThenBy(x => x.Preference.WorkingPluginId)];
    }

    private void DrawRows(List<Row> rows)
    {
        PluginAudioPreference? removed = null;

        foreach (var (preference, plugin) in rows)
        {
            using var id = ImRaii.PushId(preference.WorkingPluginId.ToString());

            var height = 32 * ImGuiHelpers.GlobalScale;
            var rowY = ImGui.GetCursorPosY();
            DrawPlugin(plugin, height);

            ImGui.SameLine();
            ImGui.SetCursorPos(new Vector2(
                ImGui.GetWindowWidth() - (320 * ImGuiHelpers.GlobalScale),
                rowY + ((height - ImGui.GetFrameHeight()) / 2)));

            this.DrawMute(preference);
            ImGui.SameLine();
            this.DrawVolume(preference);

            if (this.HasPreference(preference.WorkingPluginId))
            {
                ImGui.SameLine();
                if (ImGuiComponents.IconButton("###remove", FontAwesomeIcon.Trash))
                    removed = preference;

                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(Loc.Localize("DalamudSettingsAudioRemove", "Remove this override"));
            }

            ImGui.SetCursorPosY(rowY + height + ImGui.GetStyle().ItemSpacing.Y);
        }

        if (removed == null)
            return;

        this.preferences.Remove(removed);
        this.Preview();
    }

    private void DrawMute(PluginAudioPreference preference)
    {
        var icon = preference.IsMuted ? FontAwesomeIcon.VolumeMute : FontAwesomeIcon.VolumeUp;
        if (ImGuiComponents.IconButton("###mute", icon))
        {
            preference.IsMuted = !preference.IsMuted;
            this.Apply(preference);
        }

        if (!ImGui.IsItemHovered())
            return;

        ImGui.SetTooltip(preference.IsMuted
                             ? Loc.Localize("DalamudSettingsAudioUnmute", "Unmute this plugin")
                             : Loc.Localize("DalamudSettingsAudioMute", "Mute this plugin"));
    }

    private void DrawVolume(PluginAudioPreference preference)
    {
        using var disabled = ImRaii.Disabled(preference.IsMuted);

        var percent = preference.Volume * 100;
        if (!DrawSlider(ref percent, this.UpdateLevel(preference.WorkingPluginId)))
            return;

        preference.Volume = percent / 100;
        this.Apply(preference);
    }

    private float UpdateLevel(Guid pluginId)
    {
        var current = Math.Min(Service<AudioManager>.Get().GetPluginLevel(pluginId), 1);
        var decayed = Math.Max(this.levels.GetValueOrDefault(pluginId) - (LevelDecayPerSecond * ImGui.GetIO().DeltaTime), 0);

        return this.levels[pluginId] = current > decayed ? current : decayed;
    }

    private void DrawAddButton()
    {
        var pickerId = DalamudComponents.DrawPluginPicker(
            "###audioPicker", ref this.pickerSearch, this.OnPluginPicked, x => this.HasPreference(x.EffectiveWorkingPluginId));

        const FontAwesomeIcon addButtonIcon = FontAwesomeIcon.Plus;
        var addButtonText = Loc.Localize("DalamudSettingsAudioAdd", "Add new override");

        ImGuiHelpers.CenterCursorFor(ImGuiComponents.GetIconButtonWithTextWidth(addButtonIcon, addButtonText));
        if (!ImGuiComponents.IconButtonWithText(addButtonIcon, addButtonText))
            return;

        this.pickerSearch = string.Empty;
        ImGui.OpenPopup(pickerId);
    }

    private void OnPluginPicked(LocalPlugin plugin)
    {
        var id = plugin.EffectiveWorkingPluginId;
        if (id == Guid.Empty)
            throw new InvalidOperationException("Plugin ID is empty.");

        this.Apply(new(id));
    }

    private bool HasPreference(Guid pluginId) => this.preferences.Any(x => x.WorkingPluginId == pluginId);

    private void Apply(PluginAudioPreference preference)
    {
        if (!this.HasPreference(preference.WorkingPluginId))
            this.preferences.Add(preference);

        this.Preview();
    }

    private void Preview() => Service<AudioManager>.Get().ApplyPreferences(this.preferences);

    private readonly record struct Row(PluginAudioPreference Preference, LocalPlugin? Plugin);
}
