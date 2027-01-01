using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Numerics;

using CheapLoc;

using Dalamud.Bindings.ImGui;
using Dalamud.Configuration.Internal;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;

namespace Dalamud.Interface.Internal.Windows.Settings.Tabs;

[SuppressMessage("StyleCop.CSharp.DocumentationRules", "SA1600:Elements should be documented", Justification = "Internals")]
internal sealed class SettingsTabDtr : SettingsTab
{
    private readonly Dictionary<string, bool> unsavedWasShown = [];

    private List<string>? dtrOrder;
    private int dtrSpacing;
    private bool dtrSwapDirection;

    public override string Title => Loc.Localize("DalamudSettingsServerInfoBar", "Server Info Bar");

    public override SettingsOpenKind Kind => SettingsOpenKind.ServerInfoBar;

    public override FontAwesomeIcon Icon => FontAwesomeIcon.Wifi;

    public override SettingsEntry[] Entries { get; } = [];

    public override void Draw()
    {
        ImGui.TextColoredWrapped(ImGuiColors.DalamudGrey, Loc.Localize("DalamudSettingServerInfoBarHint", "Plugins can put additional information into your server information bar (where world & time can be seen).\nYou can reorder and disable these here."));

        ImGuiHelpers.ScaledDummy(10);

        var configuration = Service<DalamudConfiguration>.Get();
        var dtrBar = Service<DtrBar>.Get();

        var order = configuration.DtrOrder!.Where(x => dtrBar.HasEntry(x)).ToList();
        var ignore = configuration.DtrIgnore!.Where(x => dtrBar.HasEntry(x)).ToList();
        var orderLeft = configuration.DtrOrder!.Where(x => !order.Contains(x)).ToList();
        var ignoreLeft = configuration.DtrIgnore!.Where(x => !ignore.Contains(x)).ToList();

        if (order.Count == 0)
        {
            ImGui.TextColoredWrapped(ImGuiColors.DalamudGrey, Loc.Localize("DalamudSettingServerInfoBarDidNone", "You have no plugins that use this feature."));
        }

        var isOrderChange = false;
        Span<Vector2> upButtonCenters = stackalloc Vector2[order.Count];
        Span<Vector2> downButtonCenters = stackalloc Vector2[order.Count];
        scoped Span<Vector2> moveMouseTo = default;
        var moveMouseToIndex = -1;
        for (var i = 0; i < order.Count; i++)
        {
            var title = order[i];

            // TODO: Maybe we can also resort the rest of the bar in the future?
            // var isRequired = search is Configuration.SearchSetting.Internal or Configuration.SearchSetting.MacroLinks;

            ImGui.PushFont(UiBuilder.IconFont);

            var arrowUpText = $"{FontAwesomeIcon.ArrowUp.ToIconString()}##{title}";
            if (i == 0)
            {
                ImGuiComponents.DisabledButton(arrowUpText);
            }
            else
            {
                if (ImGui.Button(arrowUpText))
                {
                    (order[i], order[i - 1]) = (order[i - 1], order[i]);
                    isOrderChange = true;
                    moveMouseToIndex = i - 1;
                    moveMouseTo = upButtonCenters;
                }
            }

            upButtonCenters[i] = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2;

            ImGui.SameLine();

            var arrowDownText = $"{FontAwesomeIcon.ArrowDown.ToIconString()}##{title}";
            if (i == order.Count - 1)
            {
                ImGuiComponents.DisabledButton(arrowDownText);
            }
            else
            {
                if (ImGui.Button(arrowDownText) && i != order.Count - 1)
                {
                    (order[i], order[i + 1]) = (order[i + 1], order[i]);
                    isOrderChange = true;
                    moveMouseToIndex = i + 1;
                    moveMouseTo = downButtonCenters;
                }
            }

            downButtonCenters[i] = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2;

            ImGui.PopFont();

            ImGui.SameLine();

            // if (isRequired) {
            //     ImGui.Text($"Search in {name}");
            // } else {

            var isShown = ignore.All(x => x != title);
            var nextIsShow = isShown;
            if (ImGui.Checkbox($"{title}###dtrEntry{i}", ref nextIsShow) && nextIsShow != isShown)
            {
                if (nextIsShow)
                    ignore.Remove(title);
                else
                    ignore.Add(title);

                this.unsavedWasShown.TryAdd(title, isShown);
                if (this.unsavedWasShown[title] == nextIsShow)
                    this.unsavedWasShown.Remove(title);

                dtrBar.MakeDirty(title);
            }

            // }
        }

        if (moveMouseToIndex >= 0 && moveMouseToIndex < moveMouseTo.Length)
        {
            ImGui.GetIO().WantSetMousePos = true;
            ImGui.GetIO().MousePos = moveMouseTo[moveMouseToIndex];
        }

        configuration.DtrOrder = [.. order, .. orderLeft];
        configuration.DtrIgnore = [.. ignore, .. ignoreLeft];

        if (isOrderChange)
            dtrBar.ApplySort();

        ImGuiHelpers.ScaledDummy(10);

        ImGui.Text(Loc.Localize("DalamudSettingServerInfoBarSpacing", "Server Info Bar spacing"));
        ImGui.TextColoredWrapped(ImGuiColors.DalamudGrey, Loc.Localize("DalamudSettingServerInfoBarSpacingHint", "Configure the amount of space between entries in the server info bar here."));
        ImGui.SliderInt("##Spacing"u8, ref this.dtrSpacing, 0, 40);

        ImGui.Text(Loc.Localize("DalamudSettingServerInfoBarDirection", "Server Info Bar direction"));
        ImGui.TextColoredWrapped(ImGuiColors.DalamudGrey, Loc.Localize("DalamudSettingServerInfoBarDirectionHint", "If checked, the Server Info Bar elements will expand to the right instead of the left."));
        ImGui.Checkbox(Loc.Localize("DalamudSettingServerInfoBarDirection", "Swap Direction"), ref this.dtrSwapDirection);

        base.Draw();
    }

    public override void OnClose()
    {
        var configuration = Service<DalamudConfiguration>.Get();
        configuration.DtrOrder = this.dtrOrder;

        var unchanged = configuration.DtrIgnore!.Where(x => !this.unsavedWasShown.ContainsKey(x));
        var restored = this.unsavedWasShown.Where(x => !x.Value).Select(x => x.Key);
        configuration.DtrIgnore = [.. unchanged, .. restored];
        this.unsavedWasShown.Clear();

        // Unsaved edits may already be saved if something else saved the config while this tab was open
        configuration.QueueSave();

        base.OnClose();
    }

    public override void Load()
    {
        var configuration = Service<DalamudConfiguration>.Get();

        this.dtrSpacing = configuration.DtrSpacing;
        this.dtrSwapDirection = configuration.DtrSwapDirection;

        this.dtrOrder = configuration.DtrOrder;

        base.Load();
    }

    public override void Save()
    {
        var configuration = Service<DalamudConfiguration>.Get();

        configuration.DtrSpacing = this.dtrSpacing;
        configuration.DtrSwapDirection = this.dtrSwapDirection;

        this.dtrOrder = configuration.DtrOrder;
        this.unsavedWasShown.Clear();

        base.Save();
    }
}
