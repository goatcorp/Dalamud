using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using CheapLoc;

using Dalamud.Bindings.ImGui;
using Dalamud.Bindings.ImPlot;
using Dalamud.Configuration.Internal;
using Dalamud.Console;
using Dalamud.Game;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Agent;
using Dalamud.Game.ClientState;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.GamePad;
using Dalamud.Game.ClientState.Keys;
using Dalamud.Game.Gui;
using Dalamud.Game.Performance;
using Dalamud.Hooking;
using Dalamud.Interface.Animation.EasingFunctions;
using Dalamud.Interface.Colors;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.ImGuiNotification.Internal;
using Dalamud.Interface.Internal.Badge;
using Dalamud.Interface.Internal.DesignSystem;
using Dalamud.Interface.Internal.Windows;
using Dalamud.Interface.Internal.Windows.Data;
using Dalamud.Interface.Internal.Windows.PluginInstaller;
using Dalamud.Interface.Internal.Windows.SelfTest;
using Dalamud.Interface.Internal.Windows.Settings;
using Dalamud.Interface.Internal.Windows.StyleEditor;
using Dalamud.Interface.ManagedFontAtlas.Internals;
using Dalamud.Interface.Style;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Logging.Internal;
using Dalamud.Plugin.Internal;
using Dalamud.Plugin.SelfTest.Internal;
using Dalamud.Storage.Assets;
using Dalamud.Utility;

using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

using Serilog.Events;

using CSFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;

namespace Dalamud.Interface.Internal;

/// <summary>
/// This plugin implements all the Dalamud interface separately, to allow for reloading of the interface and rapid prototyping.
/// </summary>
[ServiceManager.EarlyLoadedService]
internal class DalamudInterface : IInternalDisposableService
{
    private const float CreditsDarkeningMaxAlpha = 0.8f;

    private static readonly ModuleLog Log = ModuleLog.Create<DalamudInterface>();

    private readonly Dalamud dalamud;
    private readonly DalamudConfiguration configuration;
    private readonly InterfaceManager interfaceManager;

    private readonly ChangelogWindow changelogWindow;
    private readonly ColorDemoWindow colorDemoWindow;
    private readonly ComponentDemoWindow componentDemoWindow;
    private readonly DataWindow dataWindow;
    private readonly GamepadModeNotifier gamepadModeNotifier;
    private readonly ConsoleWindow consoleWindow;
    private readonly PluginStatWindow pluginStatWindow;
    private readonly PluginInstallerWindow pluginWindow;
    private readonly SettingsWindow settingsWindow;
    private readonly SelfTestWindow selfTestWindow;
    private readonly StyleEditorWindow styleEditorWindow;
    private readonly TitleScreenMenuWindow titleScreenMenuWindow;
    private readonly ProfilerWindow profilerWindow;
    private readonly BranchSwitcherWindow branchSwitcherWindow;
    private readonly HitchSettingsWindow hitchSettingsWindow;

    private readonly OutCubic creditsDarkeningAnimation = new(TimeSpan.FromSeconds(10));
    private bool isCreditsDarkening = false;

    private bool hasDrawError = false;
    private Exception? lastDrawError = null;
    private bool isDrawSuppressed = false;

#if DEBUG
    private bool isImGuiDrawDevMenu = true;
#else
    private bool isImGuiDrawDevMenu = false;
#endif

#if BOOT_AGING
        private bool signaledBoot = false;
#endif

    private bool isImGuiDrawDemoWindow = false;
    private bool isImPlotDrawDemoWindow = false;
    private bool isImGuiTestWindowsInMonospace = false;
    private bool isImGuiDrawMetricsWindow = false;

    [ServiceManager.ServiceConstructor]
    private DalamudInterface(
        Dalamud dalamud,
        DalamudConfiguration configuration,
        FontAtlasFactory fontAtlasFactory,
        InterfaceManager interfaceManager,
        PluginImageCache pluginImageCache,
        DalamudAssetManager dalamudAssetManager,
        Framework framework,
        ClientState clientState,
        TitleScreenMenu titleScreenMenu,
        GameGui gameGui,
        ConsoleManager consoleManager,
        AddonLifecycle addonLifecycle,
        SelfTestRegistry selfTestRegistry,
        NativeProfiler nativeProfiler)
    {
        this.dalamud = dalamud;
        this.configuration = configuration;
        this.interfaceManager = interfaceManager;

        this.WindowSystem = new WindowSystem("DalamudCore");

        this.colorDemoWindow = new ColorDemoWindow { IsOpen = false };
        this.componentDemoWindow = new ComponentDemoWindow { IsOpen = false };
        this.dataWindow = new DataWindow(this.WindowSystem) { IsOpen = false };
        this.gamepadModeNotifier = new GamepadModeNotifier(fontAtlasFactory);
        this.consoleWindow = new ConsoleWindow(configuration) { IsOpen = configuration.LogOpenAtStartup };
        this.pluginStatWindow = new PluginStatWindow(nativeProfiler) { IsOpen = false };
        this.pluginWindow = new PluginInstallerWindow(pluginImageCache, configuration) { IsOpen = false };
        this.settingsWindow = new SettingsWindow { IsOpen = false };
        this.selfTestWindow = new SelfTestWindow(selfTestRegistry) { IsOpen = false };
        this.styleEditorWindow = new StyleEditorWindow { IsOpen = false };
        this.titleScreenMenuWindow = new TitleScreenMenuWindow(
            clientState,
            configuration,
            dalamudAssetManager,
            fontAtlasFactory,
            framework,
            gameGui,
            titleScreenMenu,
            consoleManager,
            addonLifecycle)
        {
            IsOpen = false,
        };
        this.changelogWindow = new ChangelogWindow(
            this.titleScreenMenuWindow,
            fontAtlasFactory,
            dalamudAssetManager,
            gameGui,
            framework)
        {
            IsOpen = false,
        };
        this.profilerWindow = new ProfilerWindow { IsOpen = false };
        this.branchSwitcherWindow = new BranchSwitcherWindow { IsOpen = false };
        this.hitchSettingsWindow = new HitchSettingsWindow { IsOpen = false };

        this.WindowSystem.AddWindow(this.changelogWindow);
        this.WindowSystem.AddWindow(this.colorDemoWindow);
        this.WindowSystem.AddWindow(this.componentDemoWindow);
        this.WindowSystem.AddWindow(this.dataWindow);
        this.WindowSystem.AddWindow(this.consoleWindow);
        this.WindowSystem.AddWindow(this.pluginStatWindow);
        this.WindowSystem.AddWindow(this.pluginWindow);
        this.WindowSystem.AddWindow(this.settingsWindow);
        this.WindowSystem.AddWindow(this.selfTestWindow);
        this.WindowSystem.AddWindow(this.styleEditorWindow);
        this.WindowSystem.AddWindow(this.titleScreenMenuWindow);
        this.WindowSystem.AddWindow(this.profilerWindow);
        this.WindowSystem.AddWindow(this.branchSwitcherWindow);
        this.WindowSystem.AddWindow(this.hitchSettingsWindow);

        this.interfaceManager.ShowAsserts = configuration.DevMode == true &&
                                            configuration.ImGuiAssertsEnabledAtStartup == true;

        this.isImGuiDrawDevMenu = this.isImGuiDrawDevMenu || configuration.DevBarOpenAtStartup;

        this.interfaceManager.Draw += this.OnDraw;

        Service<InterfaceManager.InterfaceManagerWithScene>.GetAsync().ContinueWith(
            _ =>
            {
                titleScreenMenu.AddEntryCore(
                    Loc.Localize("TSMDalamudPlugins", "Plugin Installer"),
                    new ForwardingSharedImmediateTexture(dalamudAssetManager.GetDalamudTextureWrap(DalamudAsset.LogoSmall)),
                    this.OpenPluginInstaller);
                titleScreenMenu.AddEntryCore(
                    Loc.Localize("TSMDalamudSettings", "Dalamud Settings"),
                    new ForwardingSharedImmediateTexture(dalamudAssetManager.GetDalamudTextureWrap(DalamudAsset.LogoSmall)),
                    this.OpenSettings);

                titleScreenMenu.AddEntryCore(
                    "Toggle Dev Menu",
                    new ForwardingSharedImmediateTexture(dalamudAssetManager.GetDalamudTextureWrap(DalamudAsset.LogoSmall)),
                    () => Service<DalamudInterface>.GetNullable()?.ToggleDevMenu(),
                    VirtualKey.SHIFT);

                if (Versioning.GetActiveTrack() != "release" || configuration.DevMode == true)
                {
                    titleScreenMenu.AddEntryCore(
                        Loc.Localize("TSMDalamudDevMenu", "Developer Menu"),
                        new ForwardingSharedImmediateTexture(dalamudAssetManager.GetDalamudTextureWrap(DalamudAsset.LogoSmall)),
                        () => this.isImGuiDrawDevMenu = !this.isImGuiDrawDevMenu);
                }
            });

        this.creditsDarkeningAnimation.Point1 = Vector2.Zero;
        this.creditsDarkeningAnimation.Point2 = new Vector2(CreditsDarkeningMaxAlpha);

        // This is temporary, until we know the repercussions of vtable hooking mode
        consoleManager.AddCommand(
            "dalamud.interface.swapchain_mode",
            "Set swapchain hooking mode",
            (string mode) =>
            {
                switch (mode)
                {
                    case "vtable":
                        this.configuration.SwapChainHookMode = SwapChainHelper.HookMode.VTable;
                        break;
                    case "bytecode":
                        this.configuration.SwapChainHookMode = SwapChainHelper.HookMode.ByteCode;
                        break;
                    default:
                        Log.Error("Unknown swapchain mode: {Mode}", mode);
                        return false;
                }

                this.configuration.QueueSave();
                return true;
            });
    }

    private delegate nint CrashDebugDelegate(nint self);

    /// <summary>
    /// Gets the number of frames since Dalamud has loaded.
    /// </summary>
    public ulong FrameCount { get; private set; }

    /// <summary>
    /// Gets the <see cref="WindowSystem"/> controlling all Dalamud-internal windows.
    /// </summary>
    public WindowSystem WindowSystem { get; init; }

    /// <summary>
    /// Gets or sets a value indicating whether the /xldev menu is open.
    /// </summary>
    public bool IsDevMenuOpen
    {
        get => this.isImGuiDrawDevMenu;
        set => this.isImGuiDrawDevMenu = value;
    }

    /// <summary>
    /// Gets or sets a value indicating whether the plugin installer is open.
    /// </summary>
    public bool IsPluginInstallerOpen
    {
        get => this.pluginWindow.IsOpen;
        set => this.pluginWindow.IsOpen = value;
    }

    /// <inheritdoc/>
    void IInternalDisposableService.DisposeService()
    {
        this.interfaceManager.Draw -= this.OnDraw;

        this.WindowSystem.Windows.OfType<IDisposable>().AggregateToDisposable().Dispose();
        this.WindowSystem.RemoveAllWindows();

        this.changelogWindow.Dispose();
        this.consoleWindow.Dispose();
        this.gamepadModeNotifier.Dispose();
        this.pluginWindow.Dispose();
        this.titleScreenMenuWindow.Dispose();
    }

    #region Open

    /// <summary>
    /// Opens the <see cref="ChangelogWindow"/>.
    /// </summary>
    public void OpenChangelogWindow() => this.changelogWindow.IsOpen = true;

    /// <summary>
    /// Opens the <see cref="ColorDemoWindow"/>.
    /// </summary>
    public void OpenColorsDemoWindow() => this.colorDemoWindow.IsOpen = true;

    /// <summary>
    /// Opens the <see cref="ComponentDemoWindow"/>.
    /// </summary>
    public void OpenComponentDemoWindow() => this.componentDemoWindow.IsOpen = true;

    /// <summary>
    /// Opens the <see cref="DataWindow"/>.
    /// </summary>
    /// <param name="dataKind">The data kind to switch to after opening.</param>
    public void OpenDataWindow(string? dataKind = null)
    {
        this.dataWindow.IsOpen = true;
        if (dataKind != null && this.dataWindow.IsOpen)
        {
            this.dataWindow.SetDataKind(dataKind);
        }
    }

    /// <summary>
    /// Opens the dev menu bar.
    /// </summary>
    public void OpenDevMenu() => this.isImGuiDrawDevMenu = true;

    /// <summary>
    /// Opens the <see cref="ConsoleWindow"/>.
    /// </summary>
    /// <param name="textFilter">The filter to set, if not null.</param>
    public void OpenLogWindow(string? textFilter = "")
    {
        if (textFilter != null)
        {
            this.consoleWindow.TextFilter = textFilter;
        }

        this.consoleWindow.IsOpen = true;
        this.consoleWindow.BringToFront();
    }

    /// <summary>
    /// Opens the <see cref="PluginStatWindow"/>.
    /// </summary>
    public void OpenPluginStats()
    {
        this.pluginStatWindow.IsOpen = true;
        this.pluginStatWindow.BringToFront();
    }

    /// <summary>
    /// Opens the <see cref="PluginInstallerWindow"/> on the plugin installed.
    /// </summary>
    public void OpenPluginInstaller()
    {
        this.pluginWindow.OpenTo(this.configuration.PluginInstallerOpen);
        this.pluginWindow.BringToFront();
    }

    /// <summary>
    /// Opens the <see cref="PluginInstallerWindow"/> on the specified page.
    /// </summary>
    /// <param name="kind">The page of the installer to open.</param>
    public void OpenPluginInstallerTo(PluginInstallerOpenKind kind)
    {
        this.pluginWindow.OpenTo(kind);
        this.pluginWindow.BringToFront();
    }

    /// <summary>
    /// Opens the <see cref="SettingsWindow"/>.
    /// </summary>
    public void OpenSettings()
    {
        this.settingsWindow.IsOpen = true;
        this.settingsWindow.BringToFront();
    }

    /// <summary>
    /// Opens the <see cref="SettingsWindow"/> on the specified tab.
    /// </summary>
    /// <param name="kind">The tab of the settings to open.</param>
    public void OpenSettingsTo(SettingsOpenKind kind)
    {
        this.settingsWindow.OpenTo(kind);
        this.settingsWindow.BringToFront();
    }

    /// <summary>
    /// Opens the <see cref="SelfTestWindow"/>.
    /// </summary>
    public void OpenSelfTest()
    {
        this.selfTestWindow.IsOpen = true;
        this.selfTestWindow.BringToFront();
    }

    /// <summary>
    /// Opens the <see cref="StyleEditorWindow"/>.
    /// </summary>
    public void OpenStyleEditor()
    {
        this.styleEditorWindow.IsOpen = true;
        this.styleEditorWindow.BringToFront();
    }

    /// <summary>
    /// Opens the <see cref="ProfilerWindow"/>.
    /// </summary>
    public void OpenProfiler()
    {
        this.profilerWindow.IsOpen = true;
        this.profilerWindow.BringToFront();
    }

    /// <summary>
    /// Opens the <see cref="HitchSettingsWindow"/>.
    /// </summary>
    public void OpenHitchSettings()
    {
        this.hitchSettingsWindow.IsOpen = true;
        this.hitchSettingsWindow.BringToFront();
    }

    /// <summary>
    /// Opens the <see cref="BranchSwitcherWindow"/>.
    /// </summary>
    public void OpenBranchSwitcher()
    {
        this.branchSwitcherWindow.IsOpen = true;
        this.branchSwitcherWindow.BringToFront();
    }

    #endregion

    #region Toggle

    /// <summary>
    /// Toggles the <see cref="ChangelogWindow"/>.
    /// </summary>
    public void ToggleChangelogWindow() => this.changelogWindow.Toggle();

    /// <summary>
    /// Toggles the <see cref="ColorDemoWindow"/>.
    /// </summary>
    public void ToggleColorsDemoWindow() => this.colorDemoWindow.Toggle();

    /// <summary>
    /// Toggles the <see cref="ComponentDemoWindow"/>.
    /// </summary>
    public void ToggleComponentDemoWindow() => this.componentDemoWindow.Toggle();

    /// <summary>
    /// Toggles the <see cref="DataWindow"/>.
    /// </summary>
    /// <param name="dataKind">The data kind to switch to after opening.</param>
    public void ToggleDataWindow(string? dataKind = null)
    {
        this.dataWindow.Toggle();
        if (dataKind != null && this.dataWindow.IsOpen)
        {
            this.dataWindow.SetDataKind(dataKind);
        }
    }

    /// <summary>
    /// Toggles the dev menu bar.
    /// </summary>
    public void ToggleDevMenu() => this.isImGuiDrawDevMenu ^= true;

    /// <summary>
    /// Toggles the <see cref="ConsoleWindow"/>.
    /// </summary>
    public void ToggleLogWindow() => this.consoleWindow.Toggle();

    /// <summary>
    /// Toggles the <see cref="PluginStatWindow"/>.
    /// </summary>
    public void TogglePluginStatsWindow() => this.pluginStatWindow.Toggle();

    /// <summary>
    /// Toggles the <see cref="PluginInstallerWindow"/>.
    /// </summary>
    /// <param name="kind">The page of the installer to open.</param>
    public void TogglePluginInstallerWindowTo(PluginInstallerOpenKind kind) => this.pluginWindow.ToggleTo(kind);

    /// <summary>
    /// Toggles the <see cref="SettingsWindow"/>.
    /// </summary>
    public void ToggleSettingsWindow() => this.settingsWindow.Toggle();

    /// <summary>
    /// Toggles the <see cref="SelfTestWindow"/>.
    /// </summary>
    public void ToggleSelfTestWindow() => this.selfTestWindow.Toggle();

    /// <summary>
    /// Toggles the <see cref="StyleEditorWindow"/>.
    /// </summary>
    public void ToggleStyleEditorWindow() => this.styleEditorWindow.Toggle();

    /// <summary>
    /// Toggles the <see cref="ProfilerWindow"/>.
    /// </summary>
    public void ToggleProfilerWindow() => this.profilerWindow.Toggle();

    /// <summary>
    /// Toggles the <see cref="BranchSwitcherWindow"/>.
    /// </summary>
    public void ToggleBranchSwitcher() => this.branchSwitcherWindow.Toggle();

    #endregion

    /// <summary>
    /// Sets the current search text for the plugin installer.
    /// </summary>
    /// <param name="text">The search term.</param>
    public void SetPluginInstallerSearchText(string text)
    {
        this.pluginWindow.SetSearchText(text);
    }

    /// <summary>
    /// Sets the current search text for the settings window.
    /// </summary>
    /// <param name="text">The search term.</param>
    public void SetSettingsSearchText(string text)
    {
        this.settingsWindow.SetSearchText(text);
    }

    /// <summary>
    /// Toggle the screen darkening effect used for the credits.
    /// </summary>
    /// <param name="status">Whether to turn the effect on.</param>
    public void SetCreditsDarkeningAnimation(bool status)
    {
        this.isCreditsDarkening = status;

        if (status)
            this.creditsDarkeningAnimation.Restart();
    }

    /// <inheritdoc cref="DataWindow.GetWidget{T}"/>
    public T GetDataWindowWidget<T>() where T : IDataWindowWidget => this.dataWindow.GetWidget<T>();

    /// <summary>Sets the data window current widget.</summary>
    /// <param name="widget">Widget to set current.</param>
    public void SetDataWindowWidget(IDataWindowWidget widget) => this.dataWindow.CurrentWidget = widget;

    /// <summary>
    /// Play an animation when a badge has been unlocked.
    /// </summary>
    /// <param name="badge">The badge that has been unlocked.</param>
    public void StartBadgeUnlockAnimation(BadgeInfo badge)
    {
        var badgeTexture = Service<DalamudAssetManager>.Get().GetDalamudTextureWrap(DalamudAsset.BadgeAtlas);
        var uvs = badge.GetIconUv(badgeTexture.Width, badgeTexture.Height);

        // TODO: Make it more fancy?
        Service<NotificationManager>.Get().AddNotification(
            new Notification
            {
                Title = "Badge unlocked!",
                Content = $"You unlocked the badge '{badge.Name()}'",
                Type = NotificationType.Success,
            });
    }

    private void OnDraw()
    {
        this.FrameCount++;

#if BOOT_AGING
            if (this.frameCount > 500 && !this.signaledBoot)
            {
                this.signaledBoot = true;

                System.Threading.Tasks.Task.Run(async () =>
                {
                    using var client = new System.Net.Http.HttpClient();
                    await client.PostAsync("http://localhost:1415/aging/success", new System.Net.Http.StringContent(string.Empty));
                });
            }
#endif

        this.DrawGamepadNotifier();

        if (!this.hasDrawError && !this.isDrawSuppressed)
        {
            try
            {
                this.DrawHiddenDevMenuOpener();
                this.DrawDevMenu();
                this.DrawTitleScreenBadges();

                if (Service<GameGui>.Get().GameUiHidden)
                    return;

                this.WindowSystem.Draw();

                if (this.isImGuiTestWindowsInMonospace)
                    ImGui.PushFont(InterfaceManager.MonoFont);

                if (this.isImGuiDrawDemoWindow)
                    ImGui.ShowDemoWindow(ref this.isImGuiDrawDemoWindow);

                if (this.isImPlotDrawDemoWindow)
                    ImPlot.ShowDemoWindow(ref this.isImPlotDrawDemoWindow);

                if (this.isImGuiDrawMetricsWindow)
                    ImGui.ShowMetricsWindow(ref this.isImGuiDrawMetricsWindow);

                if (this.isImGuiTestWindowsInMonospace)
                    ImGui.PopFont();

                if (this.isCreditsDarkening)
                    this.DrawCreditsDarkeningAnimation();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error during OnDraw");
                this.hasDrawError = true;
                this.lastDrawError = ex;
            }
        }

        if (this.hasDrawError)
            this.DrawInternalErrorWindow();
    }

    /// <summary>
    /// Draws the gamepad mode notifier while inputs are caught.
    /// </summary>
    private void DrawGamepadNotifier()
    {
        var gamepadState = Service<GamepadState>.GetNullable();
        if (gamepadState?.EnableGamepadNav != true)
        {
            return;
        }

        try
        {
            this.gamepadModeNotifier.Draw();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error drawing gamepad mode notifier, disabling gamepad mode");
            gamepadState.EnableGamepadNav = false;
        }
    }

    private void DrawInternalErrorWindow()
    {
        ImGui.SetNextWindowPos(ImGuiHelpers.MainViewport.GetCenter(), ImGuiCond.Appearing, new Vector2(0.5f));
        ImGui.SetNextWindowSizeConstraints(new Vector2(800 * ImGuiHelpers.GlobalScale, 0), new Vector2(float.MaxValue));
        ImGuiHelpers.ForceNextWindowMainViewport();
        if (!ImGui.Begin(
                Loc.Localize("DalamudInternalDrawErrorTitle", "Dalamud Error"),
                ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.End();
            return;
        }

        DalamudComponents.DrawErrorDisplay(
            Loc.Localize("DalamudInternalDrawError", "An error occurred while rendering the Dalamud interface. Some features may be unavailable, you may need to restart your game to continue using plugins.\nPlease contact us via Discord or GitHub."),
            this.lastDrawError,
            [
                (Loc.Localize("DalamudInternalDrawErrorRecoverButton", "Attempt to retry"), () =>
                    {
                        this.hasDrawError = false;
                        this.lastDrawError = null;
                        this.isDrawSuppressed = false;
                    }),
                (Loc.Localize("DalamudInternalDrawErrorIgnoreButton", "Ignore and disable Dalamud UI"), () =>
                {
                    this.hasDrawError = false;
                    this.lastDrawError = null;
                    this.isDrawSuppressed = true;
                })
            ]);

        ImGui.End();
    }

    private void DrawTitleScreenBadges()
    {
        if (!this.titleScreenMenuWindow.IsOpen)
            return;

        var badgeManager = Service<BadgeManager>.Get();
        if (!this.configuration.ShowBadgesOnTitleScreen || !badgeManager.UnlockedBadges.Any())
            return;

        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(vp.Pos);
        ImGui.SetNextWindowSize(vp.Size);
        ImGuiHelpers.ForceNextWindowMainViewport();
        ImGui.SetNextWindowBgAlpha(0f);

        ImGui.Begin(
            "###TitleScreenBadgeWindow"u8,
            ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoBringToFrontOnFocus |
            ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoScrollbar);

        var badgeAtlas = Service<DalamudAssetManager>.Get().GetDalamudTextureWrap(DalamudAsset.BadgeAtlas);
        var badgeSize = ImGuiHelpers.GlobalScale * 80;

        var iconSize = BadgeInfo.GetIconSize(badgeSize);
        var overhang = (iconSize - new Vector2(badgeSize)) / 2;

        var spacing = ImGuiHelpers.GlobalScale * 45;
        const float margin = 60f;
        const float tooltipIconScale = 0.5f;

        var corner = this.configuration.TitleScreenBadgeCorner;
        var isLeft = corner is BadgeCorner.TopLeft or BadgeCorner.BottomLeft;
        var isTop = corner is BadgeCorner.TopLeft or BadgeCorner.TopRight;
        var startPos = new Vector2(
            isLeft ? margin : vp.Size.X - margin - badgeSize,
            isTop ? margin : vp.Size.Y - margin - badgeSize);
        var step = isLeft ? badgeSize + spacing : -(badgeSize + spacing);

        // Use the mouse position in screen space for hover detection because the usual ImGui hover checks
        // don't work with this full-viewport overlay window setup.
        var mouse = ImGui.GetMousePos();

        foreach (var badge in badgeManager.UnlockedBadges)
        {
            var uvs = badge.GetIconUv(badgeAtlas.Width, badgeAtlas.Height);

            ImGui.SetCursorPos(startPos - overhang);
            ImGui.Image(badgeAtlas.Handle, iconSize, uvs.Uv0, uvs.Uv1);

            // Get the actual screen-space bounds of the badge body we just drew
            var badgeMin = ImGui.GetItemRectMin() + overhang;
            var badgeMax = ImGui.GetItemRectMax() - overhang;

            startPos.X += step;

            // Manual hit test using mouse position
            if (mouse.X >= badgeMin.X && mouse.X <= badgeMax.X && mouse.Y >= badgeMin.Y && mouse.Y <= badgeMax.Y)
            {
                ImGui.BeginTooltip();
                ImGui.PushTextWrapPos(300 * ImGuiHelpers.GlobalScale);
                ImGui.TextWrapped(badge.Name());
                ImGui.Separator();
                ImGui.TextColoredWrapped(ImGuiColors.DalamudGrey, badge.Description());
                ImGui.PopTextWrapPos();

                var trimmed = badge.GetTrimmedIconUv(badgeAtlas.Size);
                var previewSize = (trimmed.Uv1 - trimmed.Uv0) * badgeAtlas.Size * tooltipIconScale;
                ImGui.Separator();
                ImGui.Image(badgeAtlas.Handle, previewSize, trimmed.Uv0, trimmed.Uv1);

                if (!string.IsNullOrEmpty(badge.Artist))
                {
                    ImGui.TextColored(ImGuiColors.DalamudGrey, string.Format(Loc.Localize("DalamudBadgeArtist", "Art by {0}"), badge.Artist));
                }

                ImGui.EndTooltip();
            }
        }

        ImGui.End();
    }

    private void DrawCreditsDarkeningAnimation()
    {
        using var style1 = ImRaii.PushStyle(ImGuiStyleVar.WindowRounding, 0f);
        using var style2 = ImRaii.PushStyle(ImGuiStyleVar.WindowBorderSize, 0f);
        using var color = ImRaii.PushColor(ImGuiCol.WindowBg, new Vector4(0, 0, 0, 0));

        ImGui.SetNextWindowPos(ImGuiHelpers.MainViewport.Pos);
        ImGui.SetNextWindowSize(ImGuiHelpers.MainViewport.Size);
        ImGuiHelpers.ForceNextWindowMainViewport();

        this.creditsDarkeningAnimation.Update();
        ImGui.SetNextWindowBgAlpha(Math.Min(this.creditsDarkeningAnimation.EasedPoint.X, CreditsDarkeningMaxAlpha));

        ImGui.Begin(
            "###CreditsDarkenWindow"u8,
            ImGuiWindowFlags.NoInputs | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoMove |
            ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoBringToFrontOnFocus |
            ImGuiWindowFlags.NoNav);
        ImGui.End();
    }

    private void DrawHiddenDevMenuOpener()
    {
        var condition = Service<Condition>.Get();

        var windowPos = ImGui.GetMainViewport().Pos + new Vector2(20);

        using var style = ImRaii.PushStyle(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        style.Push(ImGuiStyleVar.WindowBorderSize, 0);
        style.Push(ImGuiStyleVar.FrameBorderSize, 0);

        if (!this.isImGuiDrawDevMenu && !condition.Any())
        {
            using var color = ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero);
            color.Push(ImGuiCol.ButtonActive, Vector4.Zero);
            color.Push(ImGuiCol.ButtonHovered, Vector4.Zero);
            color.Push(ImGuiCol.TextSelectedBg, new Vector4(0, 0, 0, 1));
            color.Push(ImGuiCol.Border, new Vector4(0, 0, 0, 1));
            color.Push(ImGuiCol.BorderShadow, new Vector4(0, 0, 0, 1));
            color.Push(ImGuiCol.WindowBg, new Vector4(0, 0, 0, 1));

            ImGui.SetNextWindowPos(windowPos, ImGuiCond.Always);
            ImGui.SetNextWindowBgAlpha(1);

            if (ImGui.Begin("DevMenu Opener"u8, ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoSavedSettings))
            {
                ImGui.SetNextItemWidth(40);
                if (ImGui.Button("###devMenuOpener"u8, new Vector2(20, 20)))
                    this.isImGuiDrawDevMenu = true;
            }

            ImGui.End();

            if (EnvironmentConfiguration.DalamudUseSafetyHook || Util.IsAppContainer())
            {
                ImGui.SetNextWindowPos(windowPos, ImGuiCond.Always);
                ImGui.SetNextWindowBgAlpha(1);

                if (ImGui.Begin(
                        "Disclaimer"u8,
                        ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoBackground |
                        ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove |
                        ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoMouseInputs |
                        ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoSavedSettings))
                {
                    if (EnvironmentConfiguration.DalamudUseSafetyHook)
                        ImGui.TextColoredWrapped(ImGuiColors.AttentionForeground, "sh!"u8);

                    if (Util.IsAppContainer())
                        ImGui.TextColoredWrapped(ImGuiColors.AttentionForeground, "ac!"u8);
                }

                ImGui.End();
            }
        }
    }

    private unsafe void DrawDevMenu()
    {
        if (this.isImGuiDrawDevMenu)
        {
            using var barColor = ImRaii.PushColor(ImGuiCol.WindowBg, new Vector4(0.060f, 0.060f, 0.060f, 0.773f));
            barColor.Push(ImGuiCol.MenuBarBg, Vector4.Zero);
            barColor.Push(ImGuiCol.Border, Vector4.Zero);
            barColor.Push(ImGuiCol.BorderShadow, Vector4.Zero);
            if (ImGui.BeginMainMenuBar())
            {
                var pluginManager = Service<PluginManager>.Get();

                if (ImGui.BeginMenu("Dalamud"u8))
                {
                    ImGui.MenuItem("Draw dev menu"u8, (byte*)null, ref this.isImGuiDrawDevMenu);

                    if (ImGui.MenuItem("Draw dev menu at startup"u8, (byte*)null, this.configuration.DevBarOpenAtStartup))
                    {
                        this.configuration.DevBarOpenAtStartup ^= true;
                        this.configuration.QueueSave();
                    }

                    ImGui.Separator();

                    if (ImGui.MenuItem("Open Log window"u8))
                    {
                        this.OpenLogWindow();
                    }

                    if (ImGui.BeginMenu("Set log level..."u8))
                    {
                        foreach (var logLevel in Enum.GetValues<LogEventLevel>())
                        {
                            if (ImGui.MenuItem(logLevel + "##logLevelSwitch", (byte*)null, EntryPoint.LogLevelSwitch.MinimumLevel == logLevel))
                            {
                                EntryPoint.LogLevelSwitch.MinimumLevel = logLevel;
                                this.configuration.LogLevel = logLevel;
                                this.configuration.QueueSave();
                            }
                        }

                        ImGui.EndMenu();
                    }

                    if (ImGui.MenuItem("Log Synchronously"u8, (byte*)null, this.configuration.LogSynchronously))
                    {
                        this.configuration.LogSynchronously ^= true;
                        this.configuration.QueueSave();

                        EntryPoint.InitLogging(
                            this.dalamud.StartInfo.LogPath!,
                            this.dalamud.StartInfo.BootShowConsole,
                            this.configuration.LogSynchronously,
                            this.dalamud.StartInfo.LogName);
                    }

                    ImGui.Separator();

                    if (ImGui.MenuItem("Open Data window"u8))
                    {
                        this.OpenDataWindow();
                    }

                    if (ImGui.MenuItem("Open Settings window"u8))
                    {
                        this.OpenSettings();
                    }

                    if (ImGui.MenuItem("Open Changelog window"u8))
                    {
                        this.OpenChangelogWindow();
                    }

                    if (ImGui.MenuItem("Open Components Demo"u8))
                    {
                        this.OpenComponentDemoWindow();
                    }

                    if (ImGui.MenuItem("Open Colors Demo"u8))
                    {
                        this.OpenColorsDemoWindow();
                    }

                    if (ImGui.MenuItem("Open Self-Test"u8))
                    {
                        this.OpenSelfTest();
                    }

                    if (ImGui.MenuItem("Open Style Editor"u8))
                    {
                        this.OpenStyleEditor();
                    }

                    if (ImGui.MenuItem("Open Profiler"u8))
                    {
                        this.OpenProfiler();
                    }

                    if (ImGui.MenuItem("Open Hitch Settings"u8))
                    {
                        this.OpenHitchSettings();
                    }

                    ImGui.Separator();

                    if (ImGui.MenuItem("Unload Dalamud"u8))
                    {
                        Service<Framework>.Get().UnloadDalamud();
                    }

                    if (ImGui.MenuItem("Restart game"u8))
                    {
                        Dalamud.RestartGame();
                    }

                    if (ImGui.MenuItem("Kill game"u8))
                    {
                        Process.GetCurrentProcess().Kill();
                    }

                    ImGui.Separator();

                    var addonLifecycle = Service<AddonLifecycle>.Get();
                    var agentLifecycle = Service<AgentLifecycle>.Get();

                    if (ImGui.MenuItem("Addon Lifecycle Enabled", (byte*)null, addonLifecycle.IsEnabled))
                    {
                        if (addonLifecycle.IsEnabled)
                        {
                            addonLifecycle.UnloadAddonLifecycle();
                        }
                        else
                        {
                            addonLifecycle.InitializeAddonLifecycle();
                        }
                    }

                    if (ImGui.MenuItem("Agent Lifecycle Enabled", (byte*)null, agentLifecycle.IsEnabled))
                    {
                        if (agentLifecycle.IsEnabled)
                        {
                            agentLifecycle.UnloadAgentLifecycle();
                        }
                        else
                        {
                            agentLifecycle.InitializeAgentLifecycle();
                        }
                    }

                    ImGui.Separator();

                    if (ImGui.BeginMenu("Crash game"u8))
                    {
                        if (ImGui.MenuItem("Access Violation"u8))
                        {
                            Marshal.ReadByte(IntPtr.Zero);
                        }

                        if (ImGui.MenuItem("Set UiModule to NULL"u8))
                        {
                            var framework = CSFramework.Instance();
                            framework->UIModule = (UIModule*)0;
                        }

                        if (ImGui.MenuItem("Set UiModule to invalid ptr"u8))
                        {
                            var framework = CSFramework.Instance();
                            framework->UIModule = (UIModule*)0x12345678;
                        }

                        if (ImGui.MenuItem("Deref nullptr in Hook"u8))
                        {
                            var hook = Hook<CrashDebugDelegate>.FromAddress(
                                (nint)UIModule.StaticVirtualTablePointer->GetUIInputData,
                                self =>
                                {
                                    _ = *(byte*)0;
                                    return (nint)UIModule.Instance()->GetUIInputData();
                                });
                            hook.Enable();
                        }

                        if (ImGui.MenuItem("Cause CLR fastfail"u8))
                        {
                            static void CauseFastFail()
                            {
                                // ReSharper disable once NotAccessedVariable
                                var texture = Unsafe.AsRef<AtkTexture>((void*)0x12345678);
                                texture.TextureType = TextureType.Crest;
                            }

                            Service<Game.Framework>.Get().RunOnTick(CauseFastFail);
                        }

                        if (ImGui.MenuItem("Cause ImGui assert"u8))
                        {
                            ImGui.PopStyleVar();
                            ImGui.PopStyleVar();
                        }

                        if (ImGui.MenuItem("Raise external event through boot"))
                        {
                            ErrorHandling.CrashWithContext("Tést");
                        }

                        ImGui.EndMenu();
                    }

                    if (ImGui.MenuItem("Report crashes at shutdown"u8, (byte*)null, this.configuration.ReportShutdownCrashes))
                    {
                        this.configuration.ReportShutdownCrashes ^= true;
                        this.configuration.QueueSave();
                    }

                    ImGui.Separator();

                    if (ImGui.MenuItem("Open Dalamud branch switcher"u8))
                    {
                        this.OpenBranchSwitcher();
                    }

                    ImGui.MenuItem(this.dalamud.StartInfo.GameVersion?.ToString() ?? "Unknown version", false, false);
                    ImGui.MenuItem($"D: {Versioning.GetScmVersion()} CS: {typeof(FFXIVClientStructs.ThisAssembly).Assembly.GetName().Version!}[{FFXIVClientStructs.ThisAssembly.Git.Commit}]", false, false);
                    ImGui.MenuItem($"CLR: {Environment.Version}", false, false);

                    ImGui.EndMenu();
                }

                if (ImGui.BeginMenu("GUI"u8))
                {
                    ImGui.MenuItem("Use Monospace font for following windows"u8, (byte*)null, ref this.isImGuiTestWindowsInMonospace);
                    ImGui.MenuItem("Draw ImGui demo"u8, (byte*)null, ref this.isImGuiDrawDemoWindow);
                    ImGui.MenuItem("Draw ImPlot demo"u8, (byte*)null, ref this.isImPlotDrawDemoWindow);
                    ImGui.MenuItem("Draw metrics"u8, (byte*)null, ref this.isImGuiDrawMetricsWindow);

                    ImGui.Separator();

                    if (ImGui.MenuItem("Enable assert popups"u8, (byte*)null, this.interfaceManager.ShowAsserts))
                    {
                        this.interfaceManager.ShowAsserts ^= true;
                    }

                    if (ImGui.MenuItem("Enable verbose assert logging"u8, (byte*)null, this.interfaceManager.EnableVerboseAssertLogging))
                    {
                        this.interfaceManager.EnableVerboseAssertLogging ^= true;
                    }

                    var assertsEnabled = this.configuration.ImGuiAssertsEnabledAtStartup ?? false;
                    if (ImGui.MenuItem("Enable asserts at startup"u8, (byte*)null, assertsEnabled))
                    {
                        this.configuration.ImGuiAssertsEnabledAtStartup = !assertsEnabled;
                        this.configuration.QueueSave();
                    }

                    ImGui.Separator();

                    if (ImGui.MenuItem("Clear focus"u8))
                    {
                        ImGui.SetWindowFocus((byte*)null);
                    }

                    if (ImGui.MenuItem("Dump style"u8))
                    {
                        var info = string.Empty;
                        var style = StyleModelV1.Get();
                        var enCulture = new CultureInfo("en-US");

                        foreach (var propertyInfo in typeof(StyleModel).GetProperties(BindingFlags.Public | BindingFlags.Instance))
                        {
                            if (propertyInfo.PropertyType == typeof(Vector2))
                            {
                                var vec2 = (Vector2)propertyInfo.GetValue(style)!;
                                info += $"{propertyInfo.Name} = new Vector2({vec2.X.ToString(enCulture)}f, {vec2.Y.ToString(enCulture)}f),\n";
                            }
                            else
                            {
                                info += $"{propertyInfo.Name} = {propertyInfo.GetValue(style)},\n";
                            }
                        }

                        info += "Colors = new Dictionary<string, Vector4>()\n";
                        info += "{\n";

                        foreach (var color in style.Colors)
                        {
                            info +=
                                $"{{\"{color.Key}\", new Vector4({color.Value.X.ToString(enCulture)}f, {color.Value.Y.ToString(enCulture)}f, {color.Value.Z.ToString(enCulture)}f, {color.Value.W.ToString(enCulture)}f)}},\n";
                        }

                        info += "},";

                        Log.Information(info);
                    }

                    if (ImGui.MenuItem("Show dev bar info"u8, (byte*)null, this.configuration.ShowDevBarInfo))
                    {
                        this.configuration.ShowDevBarInfo ^= true;
                    }

                    ImGui.Separator();

                    if (ImGui.MenuItem("Show loading window"u8))
                    {
                        var dialog = new LoadingDialog();
                        dialog.Show();
                    }

                    ImGui.EndMenu();
                }

                if (ImGui.BeginMenu("Game"u8))
                {
                    if (ImGui.MenuItem("Use in-game default ExceptionHandler"u8))
                    {
                        this.dalamud.UseDefaultExceptionHandler();
                    }

                    if (ImGui.MenuItem("Use in-game debug ExceptionHandler"u8))
                    {
                        this.dalamud.UseDebugExceptionHandler();
                    }

                    if (ImGui.MenuItem("Disable in-game ExceptionHandler"u8))
                    {
                        this.dalamud.UseNoExceptionHandler();
                    }

                    ImGui.EndMenu();
                }

                if (ImGui.BeginMenu("Plugins"u8))
                {
                    if (ImGui.MenuItem("Open Plugin installer"u8))
                    {
                        this.OpenPluginInstaller();
                    }

                    if (ImGui.MenuItem("Clear cached images/icons"u8))
                    {
                        this.pluginWindow?.ClearIconCache();
                    }

                    ImGui.Separator();

                    if (ImGui.MenuItem("Open Plugin Stats"u8))
                    {
                        this.OpenPluginStats();
                    }

                    if (ImGui.MenuItem("Print plugin info"u8))
                    {
                        foreach (var plugin in pluginManager.InstalledPlugins)
                        {
                            // TODO: some more here, state maybe?
                            Log.Information($"{plugin.Name}");
                        }
                    }

                    if (ImGui.MenuItem("Scan dev plugins"u8))
                    {
                        _ = pluginManager.ScanDevPluginsAsync();
                    }

                    ImGui.Separator();

                    if (ImGui.MenuItem("Load blacklisted plugins"u8, (byte*)null, pluginManager.LoadBannedPlugins))
                    {
                        pluginManager.LoadBannedPlugins ^= true;
                    }

                    if (pluginManager.SafeMode && ImGui.MenuItem("Disable Safe Mode"u8))
                    {
                        pluginManager.SafeMode = false;
                    }

                    ImGui.Separator();
                    ImGui.MenuItem("API Level:" + PluginManager.DalamudApiLevel, false, false);
                    ImGui.MenuItem("Loaded plugins:" + pluginManager.InstalledPlugins.Count(), false, false);
                    ImGui.EndMenu();
                }

                if (ImGui.BeginMenu("Localization"u8))
                {
                    var localization = Service<Localization>.Get();

                    if (ImGui.MenuItem("Export localizable"u8))
                    {
                        localization.ExportLocalizable(true);
                    }

                    if (ImGui.BeginMenu("Load language..."u8))
                    {
                        if (ImGui.MenuItem("From Fallbacks"u8))
                        {
                            localization.SetupWithFallbacks();
                        }

                        if (ImGui.MenuItem("From UICulture"u8))
                        {
                            localization.SetupWithUiCulture();
                        }

                        foreach (var applicableLangCode in Localization.ApplicableLangCodes)
                        {
                            if (ImGui.MenuItem($"Applicable: {applicableLangCode}"))
                            {
                                localization.SetupWithLangCode(applicableLangCode);
                            }
                        }

                        ImGui.EndMenu();
                    }

                    ImGui.EndMenu();
                }

                if (Service<GameGui>.Get().GameUiHidden)
                    ImGui.BeginMenu("UI is hidden..."u8, false);

                if (this.configuration.ShowDevBarInfo)
                {
                    ImGui.PushFont(InterfaceManager.MonoFont);

                    ImGui.BeginMenu($"{Versioning.GetActiveTrack() ?? "???"} on {Versioning.GetGitBranch() ?? "???"}", false);
                    ImGui.BeginMenu(Versioning.GetScmVersion(), false);
                    ImGui.BeginMenu(this.FrameCount.ToString("000000", CultureInfo.InvariantCulture), false);
                    ImGui.BeginMenu(ImGui.GetIO().Framerate.ToString("000", CultureInfo.InvariantCulture), false);
                    ImGui.BeginMenu($"W:{Util.FormatBytes(GC.GetTotalMemory(false))}", false);

                    var videoMem = this.interfaceManager.GetD3dMemoryInfo();
                    ImGui.BeginMenu(
                        !videoMem.HasValue ? "V:???" : $"V:{Util.FormatBytes(videoMem.Value.Used)}",
                        false);

                    ImGui.PopFont();
                }

                ImGui.EndMainMenuBar();
            }
        }
    }
}
