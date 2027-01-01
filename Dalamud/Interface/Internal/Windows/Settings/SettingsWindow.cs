using System.Linq;
using System.Numerics;

using CheapLoc;

using Dalamud.Bindings.ImGui;
using Dalamud.Configuration.Internal;
using Dalamud.Game.ClientState.GamePad;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Internal.DesignSystem;
using Dalamud.Interface.Internal.Windows.Settings.Tabs;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.ManagedFontAtlas.Internals;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Utility;

namespace Dalamud.Interface.Internal.Windows.Settings;

/// <summary>
/// The window that allows for general configuration of Dalamud itself.
/// </summary>
internal sealed class SettingsWindow : Window, IDisposable
{
    private const float TabRowHeight = 28;

    private readonly SettingsTab[] tabs;
    private readonly IFontAtlas privateAtlas;
    private readonly Lazy<IFontHandle> headerFont;
    private string searchInput = string.Empty;
    private bool isSearchInputPrefilled = false;

    private SettingsTab activeTab;

    /// <summary>
    /// Initializes a new instance of the <see cref="SettingsWindow"/> class.
    /// </summary>
    public SettingsWindow()
        : base(Title, ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoScrollbar)
    {
        this.Size = new Vector2(940, 610);
        this.SizeConstraints = new WindowSizeConstraints()
        {
            MinimumSize = new Vector2(940, 610),
            MaximumSize = new Vector2(1780, 940),
        };

        this.SizeCondition = ImGuiCond.FirstUseEver;

        this.tabs =
        [
            new SettingsTabGeneral(),
            new SettingsTabLook(),
            new SettingsTabAutoUpdates(),
            new SettingsTabAudio(),
            new SettingsTabDtr(),
            new SettingsTabTooltips(),
            new SettingsTabBadge(),
            new SettingsTabExperimental(),
            new SettingsTabAbout(),
        ];

        this.activeTab = this.tabs[0];

        this.privateAtlas = Service<FontAtlasFactory>
                            .Get()
                            .CreateFontAtlas(nameof(SettingsWindow), FontAtlasAutoRebuildMode.Async);
        this.headerFont = new(
            () => this.privateAtlas.NewDelegateFontHandle(
                e => e.OnPreBuild(tk => tk.AddDalamudDefaultFont(-1.5f))));
    }

    private static string Title => Loc.Localize("DalamudSettingsHeader", "Dalamud Settings") + "###XlSettings2";

    private bool IsSearching => !string.IsNullOrEmpty(this.searchInput);

    private SettingsTab? CurrentlyOpenTab => this.tabs.FirstOrDefault(tab => tab.IsOpen);

    /// <summary>
    /// Open the settings window to the tab specified by <paramref name="kind"/>.
    /// </summary>
    /// <param name="kind">The tab of the settings window to open.</param>
    public void OpenTo(SettingsOpenKind kind)
    {
        this.IsOpen = true;
        this.SelectTab(this.tabs.Single(tab => tab.Kind == kind));
    }

    /// <summary>
    /// Sets the current search text and marks it as prefilled.
    /// </summary>
    /// <param name="text">The search term.</param>
    public void SetSearchText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            this.isSearchInputPrefilled = false;
            this.searchInput = string.Empty;
        }
        else
        {
            this.isSearchInputPrefilled = true;
            this.searchInput = text;
        }
    }

    /// <inheritdoc/>
    public override void OnOpen()
    {
        var localization = Service<Localization>.Get();

        foreach (var settingsTab in this.tabs)
        {
            settingsTab.Load();
        }

        if (!this.isSearchInputPrefilled)
        {
            this.searchInput = string.Empty;
        }

        localization.LocalizationChanged += this.OnLocalizationChanged;

        base.OnOpen();
    }

    /// <inheritdoc/>
    public override void OnClose()
    {
        var configuration = Service<DalamudConfiguration>.Get();
        var interfaceManager = Service<InterfaceManager>.Get();
        var fontAtlasFactory = Service<FontAtlasFactory>.Get();
        var localization = Service<Localization>.Get();

        var scaleChanged = !Equals(ImGui.GetIO().FontGlobalScale, configuration.GlobalUiScale);
        var rebuildFont = !Equals(fontAtlasFactory.DefaultFontSpec, configuration.DefaultFontSpec);
        rebuildFont |= scaleChanged;

        ImGui.GetIO().FontGlobalScale = configuration.GlobalUiScale;
        if (scaleChanged)
        {
            interfaceManager.InvokeGlobalScaleChanged();
        }

        fontAtlasFactory.DefaultFontSpecOverride = null;

        if (rebuildFont)
        {
            interfaceManager.RebuildFonts();
            interfaceManager.InvokeFontChanged();
        }

        this.CloseOpenTab();

        if (this.isSearchInputPrefilled)
        {
            this.isSearchInputPrefilled = false;
            this.searchInput = string.Empty;
        }

        localization.LocalizationChanged -= this.OnLocalizationChanged;
    }

    /// <inheritdoc/>
    public override void Draw()
    {
        var sidebarWidth = this.GetSidebarWidth();

        using (ImRaii.Group())
        {
            this.DrawSearchBox(sidebarWidth);
            this.DrawSidebar(sidebarWidth);
        }

        ImGui.SameLine();

        using (ImRaii.Group())
        {
            this.DrawHeader();
            this.DrawContent();
        }

        var hasInvalidEntries = this.tabs.Any(x => x.Entries.Any(y => !y.IsValid));

        if (DalamudComponents.DrawFloatingSaveDiscardButtons(
                out var saveClicked,
                saveDisabled: hasInvalidEntries,
                saveDisabledTooltip: Loc.Localize("DalamudSettingsSaveBlocked", "Some settings have invalid values and cannot be saved.")))
        {
            this.IsOpen = false;
        }

        if (saveClicked)
        {
            this.Save();

            if (!ImGui.IsKeyDown(ImGuiKey.ModShift))
                this.IsOpen = false;
        }
    }

    /// <inheritdoc/>
    public void Dispose() => this.privateAtlas.Dispose();

    private float GetSidebarWidth()
    {
        var style = ImGui.GetStyle();
        var titleWidth = this.tabs.Max(tab => ImGui.CalcTextSize(tab.Title).X);
        var iconWidth = TabRowHeight * ImGuiHelpers.GlobalScale;
        var contentWidth = (style.WindowPadding.X * 2) + iconWidth + titleWidth + style.ItemSpacing.X;

        return Math.Max(180 * ImGuiHelpers.GlobalScale, contentWidth);
    }

    private void DrawSearchBox(float width)
    {
        var showClear = this.IsSearching;
        var height = ImGui.GetFrameHeight();
        var position = ImGui.GetCursorScreenPos();

        ImGuiP.RenderFrame(
            position,
            position + new Vector2(width, height),
            ImGui.GetColorU32(ImGuiCol.FrameBg),
            true,
            ImGui.GetStyle().FrameRounding);

        using var borderSize = ImRaii.PushStyle(ImGuiStyleVar.FrameBorderSize, 0f);

        using (ImRaii.PushColor(ImGuiCol.FrameBg, Vector4.Zero))
        {
            ImGui.SetNextItemWidth(showClear ? width - height : width);
            ImGui.InputTextWithHint("###searchInput"u8, Loc.Localize("DalamudSettingsSearchPlaceholder", "Search for settings..."), ref this.searchInput, 100, ImGuiInputTextFlags.AutoSelectAll);
        }

        if (!showClear)
            return;

        ImGui.SameLine(0, 0);

        using var buttonColor = ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero);
        using var iconFont = ImRaii.PushFont(UiBuilder.IconFont);

        if (ImGui.Button($"{FontAwesomeIcon.Times.ToIconString()}###clearSearch", new Vector2(height)))
            this.SetSearchText(string.Empty);
    }

    private void DrawSidebar(float width)
    {
        using var rounding = ImRaii.PushStyle(ImGuiStyleVar.ChildRounding, ImGui.GetStyle().FrameRounding);
        using var sidebar = ImRaii.Child("###settingsSidebar"u8, new Vector2(width, -1), true);
        if (!sidebar)
            return;

        foreach (var settingsTab in this.tabs)
            this.DrawSidebarItem(settingsTab);
    }

    private void DrawSidebarItem(SettingsTab settingsTab)
    {
        var isSelected = !this.IsSearching && this.activeTab == settingsTab;
        var position = ImGui.GetCursorScreenPos();
        var height = TabRowHeight * ImGuiHelpers.GlobalScale;

        if (ImGui.Selectable($"###settingsTab{settingsTab.Kind}", isSelected, ImGuiSelectableFlags.None, new Vector2(0, height)))
            this.SelectTab(settingsTab);

        var drawList = ImGui.GetWindowDrawList();
        var textColor = ImGui.GetColorU32(ImGuiCol.Text);
        var iconWidth = TabRowHeight * ImGuiHelpers.GlobalScale;

        using (ImRaii.PushFont(UiBuilder.IconFont))
        {
            var icon = settingsTab.Icon.ToIconString();
            var iconOffset = (new Vector2(iconWidth, height) - ImGui.CalcTextSize(icon)) / 2;
            drawList.AddText(position + iconOffset, textColor, icon);
        }

        var titleOffset = new Vector2(iconWidth, (height - ImGui.GetTextLineHeight()) / 2);
        drawList.AddText(position + titleOffset, textColor, settingsTab.Title);
    }

    private void DrawHeader()
    {
        var title = this.IsSearching
                        ? Loc.Localize("DalamudSettingsSearchResults", "Search Results")
                        : this.activeTab.Title;
        var height = ImGui.GetFrameHeight();
        var position = ImGui.GetCursorScreenPos();

        using (this.headerFont.Value.Push())
        {
            var offset = new Vector2(0, (height - ImGui.GetTextLineHeight()) / 2);
            ImGui.GetWindowDrawList().AddText(position + offset, ImGui.GetColorU32(ImGuiCol.Text), title);
        }

        ImGui.Dummy(new Vector2(0, height));
        ImGui.Separator();
        ImGui.Spacing();
    }

    private void DrawContent()
    {
        var isSearching = this.IsSearching;

        if (!isSearching)
            this.OpenActiveTab();
        else if (this.CurrentlyOpenTab is SettingsTabAbout)
            this.CloseOpenTab();

        var contentId = isSearching ? "search" : this.activeTab.Kind.ToString();

        // Don't add padding for the About tab (credits)
        {
            using var padding = ImRaii.PushStyle(
                ImGuiStyleVar.WindowPadding,
                new Vector2(2, 2),
                isSearching || this.activeTab is not SettingsTabAbout);
            using var borderColor = ImRaii.PushColor(
                ImGuiCol.Border,
                ImGui.GetColorU32(ImGuiCol.ChildBg));
            using var contentChild = ImRaii.Child(
                $"###settings_scrolling_{contentId}",
                new Vector2(-1, -1),
                true);
            if (contentChild)
            {
                if (isSearching)
                    this.DrawSearchResults();
                else
                    this.activeTab.Draw();
            }
        }

        if (!isSearching)
            this.activeTab.PostDraw();
    }

    private void SelectTab(SettingsTab settingsTab)
    {
        this.activeTab = settingsTab;
        this.SetSearchText(string.Empty);
    }

    private void OpenActiveTab()
    {
        if (this.activeTab.IsOpen)
            return;

        this.CloseOpenTab();
        this.activeTab.IsOpen = true;
        this.activeTab.OnOpen();
    }

    private void CloseOpenTab()
    {
        if (this.CurrentlyOpenTab is not { } openTab)
            return;

        openTab.IsOpen = false;
        openTab.OnClose();
    }

    private void DrawSearchResults()
    {
        var any = false;

        foreach (var settingsTab in this.tabs)
        {
            var eligible = settingsTab.Entries.Where(x => x.MatchesSearch(this.searchInput));

            if (!eligible.Any())
                continue;

            any |= true;

            ImGui.TextColored(ImGuiColors.DalamudGrey, settingsTab.Title);
            ImGui.Dummy(new Vector2(5));

            foreach (var settingsTabEntry in eligible)
            {
                settingsTabEntry.Draw();
                ImGuiHelpers.ScaledDummy(3);
            }

            ImGui.Separator();

            ImGui.Dummy(new Vector2(10));
        }

        if (!any)
            ImGui.TextColored(ImGuiColors.DalamudGrey, Loc.Localize("DalamudSettingsNoSearchResultsFound", "No results found..."));
    }

    private void Save()
    {
        var configuration = Service<DalamudConfiguration>.Get();

        foreach (var settingsTab in this.tabs)
        {
            settingsTab.Save();
        }

        // Apply docking flag
        if (!configuration.IsDocking)
        {
            ImGui.GetIO().ConfigFlags &= ~ImGuiConfigFlags.DockingEnable;
        }
        else
        {
            ImGui.GetIO().ConfigFlags |= ImGuiConfigFlags.DockingEnable;
        }

        // NOTE (Chiv) Toggle gamepad navigation via setting
        if (!configuration.IsGamepadNavigationEnabled)
        {
            ImGui.GetIO().BackendFlags &= ~ImGuiBackendFlags.HasGamepad;
            ImGui.GetIO().ConfigFlags &= ~ImGuiConfigFlags.NavEnableSetMousePos;

            Service<GamepadState>.Get().EnableGamepadNav = false;
        }
        else
        {
            ImGui.GetIO().BackendFlags |= ImGuiBackendFlags.HasGamepad;
            ImGui.GetIO().ConfigFlags |= ImGuiConfigFlags.NavEnableSetMousePos;
        }

        configuration.QueueSave();

        Service<InterfaceManager>.Get().RebuildFonts();
    }

    private void OnLocalizationChanged(string langCode)
    {
        this.WindowName = Title;
    }
}
