using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using CheapLoc;

using Dalamud.Bindings.ImGui;
using Dalamud.Configuration.Internal;
using Dalamud.Game;
using Dalamud.Game.Gui;
using Dalamud.Interface.Animation.EasingFunctions;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Components;
using Dalamud.Interface.GameFonts;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Interface.ManagedFontAtlas.Internals;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Internal;
using Dalamud.Plugin.Internal.AutoUpdate;
using Dalamud.Plugin.Internal.Types;
using Dalamud.Plugin.Services;
using Dalamud.Storage.Assets;
using Dalamud.Utility;

using FFXIVClientStructs.FFXIV.Client.UI;

namespace Dalamud.Interface.Internal.Windows;

/// <summary>
/// For major updates, an in-game Changelog window.
/// </summary>
internal sealed class ChangelogWindow : Window, IDisposable
{
    private const string WarrantsChangelogForMajorMinor = "10.0.";

    private const string ChangeLog =
        @"• Updated Dalamud for compatibility with Patch 7.0
• Made a lot of behind-the-scenes changes to make Dalamud and plugins more stable and reliable
• Added new functionality developers can take advantage of
• Refreshed the Dalamud/plugin installer UI
";

    private static readonly TimeSpan TitleScreenWaitTime = TimeSpan.FromSeconds(0.5f);

    private readonly TitleScreenMenuWindow tsmWindow;

    private readonly GameGui gameGui;
    private readonly DisposeSafety.ScopedFinalizer scopedFinalizer = new();
    private readonly IFontAtlas privateAtlas;
    private readonly Lazy<IFontHandle> bannerFont;
    private readonly Lazy<IDalamudTextureWrap> apiBumpExplainerTexture;
    private readonly Lazy<IDalamudTextureWrap> logoTexture;

    private readonly InOutCubic windowFade = new(TimeSpan.FromSeconds(2.5f))
    {
        Point1 = Vector2.Zero,
        Point2 = new Vector2(2f),
    };

    private readonly InOutCubic bodyFade = new(TimeSpan.FromSeconds(0.8f))
    {
        Point1 = Vector2.Zero,
        Point2 = Vector2.One,
    };

    private readonly InOutCubic titleFade = new(TimeSpan.FromSeconds(0.5f))
    {
        Point1 = Vector2.Zero,
        Point2 = Vector2.One,
    };

    private readonly InOutCubic fadeOut = new(TimeSpan.FromSeconds(0.5f))
    {
        Point1 = Vector2.One,
        Point2 = Vector2.Zero,
    };

    private State state = State.WindowFadeIn;

    private bool needFadeRestart = false;

    private bool isFadingOutForStateChange = false;
    private State? stateAfterFadeOut;

    private AutoUpdateBehavior? chosenAutoUpdateBehavior;

    private Dictionary<string, int> currentFtueLevels = [];

    private DateTime? isEligibleSince;
    private bool openedThroughEligibility;
    private PluginManager? pluginManager;
    private List<LocalPlugin> installedPlugins = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="ChangelogWindow"/> class.
    /// </summary>
    /// <param name="tsmWindow">TSM window.</param>
    /// <param name="fontAtlasFactory">An instance of <see cref="FontAtlasFactory"/>.</param>
    /// <param name="assets">An instance of <see cref="DalamudAssetManager"/>.</param>
    /// <param name="gameGui">An instance of <see cref="GameGui"/>.</param>
    /// <param name="framework">An instance of <see cref="Framework"/>.</param>
    public ChangelogWindow(
        TitleScreenMenuWindow tsmWindow,
        FontAtlasFactory fontAtlasFactory,
        DalamudAssetManager assets,
        GameGui gameGui,
        Framework framework)
        : base("What's new in Dalamud?###ChangelogWindow", ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse, true)
    {
        this.gameGui = gameGui;

        this.tsmWindow = tsmWindow;
        this.Namespace = "DalamudChangelogWindow";
        this.privateAtlas = this.scopedFinalizer.Add(
            fontAtlasFactory.CreateFontAtlas(this.Namespace, FontAtlasAutoRebuildMode.Async));
        this.bannerFont = new(
            () => this.scopedFinalizer.Add(
                this.privateAtlas.NewGameFontHandle(new(GameFontFamilyAndSize.MiedingerMid18))));

        this.apiBumpExplainerTexture = new(() => assets.GetDalamudTextureWrap(DalamudAsset.ChangelogApiBumpIcon));
        this.logoTexture = new(() => assets.GetDalamudTextureWrap(DalamudAsset.Logo));

        // If we are going to show a changelog, make sure we have the font ready, otherwise it will hitch
        if (this.WarrantsChangelog())
            _ = this.bannerFont.Value;

        framework.Update += this.FrameworkOnUpdate;
        this.scopedFinalizer.Add(() => framework.Update -= this.FrameworkOnUpdate);
    }

    private enum State
    {
        WindowFadeIn,
        ExplainerIntro,
        ExplainerApiBump,
        AskAutoUpdate,
        Links,
    }

    /// <summary>
    /// Check if a changelog should be shown.
    /// </summary>
    /// <returns>True if a changelog should be shown.</returns>
    public bool WarrantsChangelog()
    {
        if (this.pluginManager == null)
        {
            this.pluginManager = Service<PluginManager>.GetNullable();

            if (this.pluginManager != null)
            {
                this.UpdateInstalledPlugins();
                this.pluginManager.OnInstalledPluginsChanged += this.UpdateInstalledPlugins;
                this.scopedFinalizer.Add(() => this.pluginManager.OnInstalledPluginsChanged -= this.UpdateInstalledPlugins);
            }
        }

        var configuration = Service<DalamudConfiguration>.Get();
        return (string.IsNullOrEmpty(configuration.LastChangelogMajorMinor) ||
                (!WarrantsChangelogForMajorMinor.StartsWith(configuration.LastChangelogMajorMinor) &&
                 Versioning.GetAssemblyVersion().StartsWith(WarrantsChangelogForMajorMinor))) && this.installedPlugins.Count != 0;
    }

    /// <inheritdoc/>
    public override void OnOpen()
    {
        Service<DalamudInterface>.Get().SetCreditsDarkeningAnimation(true);
        this.tsmWindow.AllowDrawing = false;

        _ = this.bannerFont;

        this.isFadingOutForStateChange = false;
        this.stateAfterFadeOut = null;

        this.state = State.WindowFadeIn;
        this.windowFade.Reset();
        this.bodyFade.Reset();
        this.titleFade.Reset();
        this.fadeOut.Reset();
        this.needFadeRestart = true;

        this.chosenAutoUpdateBehavior = null;

        this.currentFtueLevels = Service<DalamudConfiguration>.Get().SeenFtueLevels;

        this.WindowName = Locs.Title + "###ChangelogWindow";

        base.OnOpen();
    }

    /// <inheritdoc/>
    public override void OnClose()
    {
        base.OnClose();

        this.tsmWindow.AllowDrawing = true;
        Service<DalamudInterface>.Get().SetCreditsDarkeningAnimation(false);

        var configuration = Service<DalamudConfiguration>.Get();

        if (this.chosenAutoUpdateBehavior.HasValue)
        {
            configuration.AutoUpdateBehavior = this.chosenAutoUpdateBehavior.Value;
        }

        configuration.SeenFtueLevels = this.currentFtueLevels;
        configuration.QueueSave();
    }

    /// <inheritdoc/>
    public override void PreDraw()
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 10f);

        base.PreDraw();

        if (this.needFadeRestart)
        {
            this.windowFade.Restart();
            this.titleFade.Restart();
            this.needFadeRestart = false;
        }

        this.windowFade.Update();
        this.titleFade.Update();
        this.fadeOut.Update();
        ImGui.SetNextWindowBgAlpha(Math.Clamp(this.windowFade.EasedPoint.X, 0, 0.9f));

        this.Size = new Vector2(900, 400);
        this.SizeCondition = ImGuiCond.Always;

        // Center the window on the main viewport
        var viewportPos = ImGuiHelpers.MainViewport.Pos;
        var viewportSize = ImGuiHelpers.MainViewport.Size;
        var windowSize = this.Size!.Value * ImGuiHelpers.GlobalScale;
        ImGui.SetNextWindowPos(new Vector2(viewportPos.X + viewportSize.X / 2 - windowSize.X / 2, viewportPos.Y + viewportSize.Y / 2 - windowSize.Y / 2));
        // ImGui.SetNextWindowPos(new Vector2(viewportSize.X / 2 - windowSize.X / 2, viewportSize.Y / 2 - windowSize.Y / 2));
    }

    /// <inheritdoc/>
    public override void PostDraw()
    {
        ImGui.PopStyleVar(3);

        this.ResetMovieTimer();

        base.PostDraw();
    }

    /// <inheritdoc/>
    public override void Draw()
    {
        void Dismiss()
        {
            var configuration = Service<DalamudConfiguration>.Get();
            configuration.LastChangelogMajorMinor = WarrantsChangelogForMajorMinor;
            configuration.QueueSave();
        }

        var windowSize = ImGui.GetWindowSize();

        var dummySize = 10 * ImGuiHelpers.GlobalScale;
        ImGui.Dummy(new Vector2(dummySize));
        ImGui.SameLine();

        var logoContainerSize = new Vector2(windowSize.X * 0.2f - dummySize, windowSize.Y);
        using (var child = ImRaii.Child("###logoContainer"u8, logoContainerSize, false))
        {
            if (!child)
                return;

            var logoSize = new Vector2(logoContainerSize.X);

            // Center the logo in the container
            ImGui.SetCursorPos(new Vector2(logoContainerSize.X / 2 - logoSize.X / 2, logoContainerSize.Y / 2 - logoSize.Y / 2));

            using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, Math.Clamp(this.windowFade.EasedPoint.X - 0.5f, 0f, 1f)))
                ImGui.Image(this.logoTexture.Value.Handle, logoSize);
        }

        ImGui.SameLine();
        ImGui.Dummy(new Vector2(dummySize));
        ImGui.SameLine();

        using (var child = ImRaii.Child("###textContainer"u8, new Vector2((windowSize.X * 0.8f) - dummySize * 4, windowSize.Y), false))
        {
            if (!child)
                return;

            ImGuiHelpers.ScaledDummy(20);

            var titleFadeVal = this.isFadingOutForStateChange ? this.fadeOut.EasedPoint.X : this.titleFade.EasedPoint.X;
            using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, Math.Clamp(titleFadeVal, 0f, 1f)))
            {
                using var font = this.bannerFont.Value.Push();

                switch (this.state)
                {
                    case State.WindowFadeIn:
                    case State.ExplainerIntro:
                        ImGuiHelpers.CenteredText(Locs.StateExplainerIntro);
                        break;

                    case State.ExplainerApiBump:
                        ImGuiHelpers.CenteredText(Locs.StateExplainerApiBump);
                        break;

                    case State.AskAutoUpdate:
                        ImGuiHelpers.CenteredText(Locs.StateAskAutoUpdate);
                        break;

                    case State.Links:
                        ImGuiHelpers.CenteredText(Locs.StateLinks);
                        break;
                }
            }

            ImGuiHelpers.ScaledDummy(8);

            if (this.state == State.WindowFadeIn && this.windowFade.EasedPoint.X > 1.5f)
            {
                this.state = State.ExplainerIntro;
                this.bodyFade.Restart();
            }

            if (this.isFadingOutForStateChange && this.fadeOut.IsDone)
            {
                this.state = this.stateAfterFadeOut ?? throw new Exception("State after fade out is null");

                this.bodyFade.Restart();
                this.titleFade.Restart();

                this.isFadingOutForStateChange = false;
                this.stateAfterFadeOut = null;
            }

            this.bodyFade.Update();
            var bodyFadeVal = this.isFadingOutForStateChange ? this.fadeOut.EasedPoint.X : this.bodyFade.EasedPoint.X;
            using (ImRaii.PushStyle(ImGuiStyleVar.Alpha, Math.Clamp(bodyFadeVal, 0, 1f)))
            {
                void GoToNextState(State nextState)
                {
                    this.isFadingOutForStateChange = true;
                    this.stateAfterFadeOut = nextState;

                    this.fadeOut.Restart();
                }

                bool DrawNextButton(State nextState)
                {
                    // Draw big, centered next button at the bottom of the window
                    var buttonHeight = 30 * ImGuiHelpers.GlobalScale;
                    var buttonText = Locs.ActionNext;
                    var buttonWidth = ImGui.CalcTextSize(buttonText).X + 40 * ImGuiHelpers.GlobalScale;
                    ImGui.SetCursorPosY(windowSize.Y - buttonHeight - (20 * ImGuiHelpers.GlobalScale));
                    ImGuiHelpers.CenterCursorFor((int)buttonWidth);

                    if (ImGui.Button(buttonText, new Vector2(buttonWidth, buttonHeight)) && !this.isFadingOutForStateChange)
                    {
                        GoToNextState(nextState);
                        return true;
                    }

                    return false;
                }

                switch (this.state)
                {
                    case State.WindowFadeIn:
                    case State.ExplainerIntro:
                        ImGui.TextWrapped(Locs.ExplainerIntroTitle);
                        ImGuiHelpers.ScaledDummy(5);
                        ImGui.TextWrapped(ChangeLog);
                        ImGuiHelpers.ScaledDummy(5);
                        ImGui.TextWrapped(Locs.ExplainerIntroLine1);
                        ImGui.TextWrapped(Locs.ExplainerIntroLine2);

                        DrawNextButton(State.ExplainerApiBump);
                        break;

                    case State.ExplainerApiBump:
                        ImGui.TextWrapped(Locs.ExplainerApiBumpLine1);
                        ImGui.TextWrapped(Locs.ExplainerApiBumpLine2);
                        ImGuiHelpers.ScaledDummy(5);
                        ImGui.TextWrapped(Locs.ExplainerApiBumpLine3);
                        ImGuiHelpers.ScaledDummy(5);
                        ImGui.TextWrapped(Locs.ExplainerApiBumpLine4);
                        ImGui.TextWrapped(Locs.ExplainerApiBumpLine5);

                        ImGuiHelpers.ScaledDummy(15);

                        ImGuiHelpers.CenterCursorFor(this.apiBumpExplainerTexture.Value.Width);
                        ImGui.Image(
                            this.apiBumpExplainerTexture.Value.Handle,
                            this.apiBumpExplainerTexture.Value.Size);

                        if (!this.currentFtueLevels.TryGetValue(FtueLevels.AutoUpdate.Name, out var autoUpdateLevel) || autoUpdateLevel < FtueLevels.AutoUpdate.AutoUpdateInitial)
                        {
                            if (DrawNextButton(State.AskAutoUpdate))
                            {
                                this.currentFtueLevels[FtueLevels.AutoUpdate.Name] = FtueLevels.AutoUpdate.AutoUpdateInitial;
                            }
                        }
                        else
                        {
                            DrawNextButton(State.Links);
                        }

                        break;

                    case State.AskAutoUpdate:
                        ImGui.TextColoredWrapped(ImGuiColors.DalamudWhite, Loc.Localize("DalamudSettingsAutoUpdateHint",
                                                "Dalamud can update your plugins automatically, making sure that you always " +
                                                "have the newest features and bug fixes. You can choose when and how auto-updates are run here."));
                        ImGuiHelpers.ScaledDummy(2);

                        ImGui.TextColoredWrapped(ImGuiColors.DalamudGrey, Loc.Localize("DalamudSettingsAutoUpdateDisclaimer1",
                                                                "You can always update your plugins manually by clicking the update button in the plugin list. " +
                                                                "You can also opt into updates for specific plugins by right-clicking them and selecting \"Always auto-update\"."));
                        ImGui.TextColoredWrapped(ImGuiColors.DalamudGrey, Loc.Localize("DalamudSettingsAutoUpdateDisclaimer2",
                                                                "Dalamud will only notify you about updates while you are idle."));

                        ImGuiHelpers.ScaledDummy(15);

                        bool DrawCenteredButton(string text, float height)
                        {
                            var buttonHeight = height * ImGuiHelpers.GlobalScale;
                            var buttonWidth = ImGui.CalcTextSize(text).X + 50 * ImGuiHelpers.GlobalScale;
                            ImGuiHelpers.CenterCursorFor((int)buttonWidth);

                            return ImGui.Button(text, new Vector2(buttonWidth, buttonHeight)) &&
                                   !this.isFadingOutForStateChange;
                        }

                        using (ImRaii.PushColor(ImGuiCol.Button, ImGuiColors.DPSRed))
                        {
                            if (DrawCenteredButton(Locs.ActionEnableAutoUpdates, 30))
                            {
                                this.chosenAutoUpdateBehavior = AutoUpdateBehavior.UpdateMainRepo;
                                GoToNextState(State.Links);
                            }
                        }

                        ImGuiHelpers.ScaledDummy(2);

                        using (ImRaii.PushStyle(ImGuiStyleVar.FrameBorderSize, 1))
                        using (var buttonColor = ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero))
                        {
                            buttonColor.Push(ImGuiCol.Border, ImGuiColors.DalamudGrey3);
                            if (DrawCenteredButton(Locs.ActionDisableAutoUpdates, 25))
                            {
                                this.chosenAutoUpdateBehavior = AutoUpdateBehavior.OnlyNotify;
                                GoToNextState(State.Links);
                            }
                        }

                        break;

                    case State.Links:
                        ImGui.TextWrapped(Locs.LinksLine1);
                        ImGui.TextWrapped(Locs.LinksLine2);

                        ImGuiHelpers.ScaledDummy(45);

                        bool CenteredIconButton(FontAwesomeIcon icon, string text)
                        {
                            var buttonWidth = ImGuiComponents.GetIconButtonWithTextWidth(icon, text);
                            ImGuiHelpers.CenterCursorFor((int)buttonWidth);
                            return ImGuiComponents.IconButtonWithText(icon, text);
                        }

                        if (CenteredIconButton(FontAwesomeIcon.Download, Locs.ActionOpenPluginInstaller))
                        {
                            Service<DalamudInterface>.Get().OpenPluginInstaller();
                            this.IsOpen = false;
                            Dismiss();
                        }

                        ImGuiHelpers.ScaledDummy(5);

                        ImGuiHelpers.CenterCursorFor(
                            (int)(ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.Globe, Locs.ActionLinkFaq) +
                            ImGuiComponents.GetIconButtonWithTextWidth(FontAwesomeIcon.LaughBeam, Locs.ActionLinkDiscord) +
                            (5 * ImGuiHelpers.GlobalScale) +
                            (ImGui.GetStyle().ItemSpacing.X * 4)));
                        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Globe, Locs.ActionLinkFaq))
                        {
                            Util.OpenLink("https://goatcorp.github.io/faq/");
                        }

                        ImGui.SameLine();
                        ImGuiHelpers.ScaledDummy(5);
                        ImGui.SameLine();

                        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.LaughBeam, Locs.ActionLinkDiscord))
                        {
                            Util.OpenLink("https://discord.gg/3NMcUV5");
                        }

                        ImGuiHelpers.ScaledDummy(5);

                        if (CenteredIconButton(FontAwesomeIcon.Heart, Locs.ActionLinkSupport))
                        {
                            Util.OpenLink("https://goatcorp.github.io/faq/support");
                        }

                        var buttonHeight = 30 * ImGuiHelpers.GlobalScale;
                        var buttonText = Locs.ActionClose;
                        var buttonWidth = ImGui.CalcTextSize(buttonText).X + 40 * ImGuiHelpers.GlobalScale;
                        ImGui.SetCursorPosY(windowSize.Y - buttonHeight - (20 * ImGuiHelpers.GlobalScale));
                        ImGuiHelpers.CenterCursorFor((int)buttonWidth);

                        if (ImGui.Button(buttonText, new Vector2(buttonWidth, buttonHeight)))
                        {
                            this.IsOpen = false;
                            Dismiss();
                        }

                        break;
                }
            }

            // Draw close button in the top right corner
            ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, 100f);
            var btnAlpha = Math.Clamp(this.windowFade.EasedPoint.X - 0.5f, 0f, 1f);
            ImGui.PushStyleColor(ImGuiCol.Button, ImGuiColors.DPSRed.WithAlpha(btnAlpha).Desaturate(0.3f));
            ImGui.PushStyleColor(ImGuiCol.Text, ImGuiColors.DalamudWhite.WithAlpha(btnAlpha));

            var childSize = ImGui.GetWindowSize();
            var closeButtonSize = 15 * ImGuiHelpers.GlobalScale;
            ImGui.SetCursorPos(new Vector2(childSize.X - closeButtonSize - (10 * ImGuiHelpers.GlobalScale), 10 * ImGuiHelpers.GlobalScale));
            if (ImGuiComponents.IconButton(FontAwesomeIcon.Times))
            {
                Dismiss();
                this.IsOpen = false;
            }

            ImGui.PopStyleColor(2);
            ImGui.PopStyleVar();

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(Locs.ActionCloseHint);
            }
        }
    }

    /// <summary>
    /// Dispose this window.
    /// </summary>
    public void Dispose()
    {
        this.scopedFinalizer.Dispose();
    }

    private void UpdateInstalledPlugins()
    {
        if (this.pluginManager != null)
            this.installedPlugins = this.pluginManager.InstalledPlugins.ToList();
    }

    private void FrameworkOnUpdate(IFramework unused)
    {
        if (!this.WarrantsChangelog())
            return;

        if (this.IsOpen)
            return;

        if (this.openedThroughEligibility)
            return;

        var isEligible = !this.gameGui.GetAddonByName("_TitleMenu"u8, 1).IsNull;

        var charaSelect = this.gameGui.GetAddonByName("CharaSelect"u8, 1);
        var charaMake = this.gameGui.GetAddonByName("CharaMake"u8, 1);
        var titleDcWorldMap = this.gameGui.GetAddonByName("TitleDCWorldMap"u8, 1);
        if (!charaMake.IsNull || !charaSelect.IsNull || !titleDcWorldMap.IsNull)
            isEligible = false;

        if (this.isEligibleSince == null && isEligible)
        {
            this.isEligibleSince = DateTime.Now;
        }
        else if (this.isEligibleSince != null && !isEligible)
        {
            this.isEligibleSince = null;
        }

        if (this.isEligibleSince != null && DateTime.Now - this.isEligibleSince > TitleScreenWaitTime)
        {
            this.IsOpen = true;
            this.openedThroughEligibility = true;
        }
    }

    private unsafe void ResetMovieTimer()
    {
        var uiModule = UIModule.Instance();
        if (uiModule == null)
            return;

        var agentModule = uiModule->GetAgentModule();
        if (agentModule == null)
            return;

        var agentLobby = agentModule->GetAgentLobby();
        if (agentLobby == null)
            return;

        agentLobby->IdleTime = 0;
    }

    private static class FtueLevels
    {
        public static class AutoUpdate
        {
            public const string Name = "AutoUpdate";
            public const int AutoUpdateInitial = 1;
        }
    }

    private static class Locs
    {
        public static string Title => Loc.Localize("ChangelogWindowTitle", "What's new in Dalamud?");

        public static string StateExplainerIntro => Loc.Localize("ChangelogWindowStateExplainerIntro", "New And Improved");

        public static string StateExplainerApiBump => Loc.Localize("ChangelogWindowStateExplainerApiBump", "Plugin Updates");

        public static string StateAskAutoUpdate => Loc.Localize("ChangelogWindowStateAskAutoUpdate", "Auto-Updates");

        public static string StateLinks => Loc.Localize("ChangelogWindowStateLinks", "Enjoy!");

        public static string ActionNext => Loc.Localize("ChangelogWindowActionNext", "Next");

        public static string ExplainerIntroTitle => Loc.Localize("ChangelogWindowExplainerIntroTitle", "Welcome to Dalamud v{0}!").Format(Versioning.GetScmVersion());

        public static string ExplainerIntroLine1 => Loc.Localize("ChangelogWindowExplainerIntroLine1", "This changelog is a quick overview of the most important changes in this version.");

        public static string ExplainerIntroLine2 => Loc.Localize("ChangelogWindowExplainerIntroLine1", "Please click next to see a quick guide to updating your plugins.");

        public static string ExplainerApiBumpLine1 => Loc.Localize("ChangelogWindowExplainerApiBumpLine1", "Take care! Due to changes in this patch, all of your plugins need to be updated and were disabled automatically.");

        public static string ExplainerApiBumpLine2 => Loc.Localize("ChangelogWindowExplainerApiBumpLine2", "This is normal and required for major game updates.");

        public static string ExplainerApiBumpLine3 => Loc.Localize("ChangelogWindowExplainerApiBumpLine3", "To update your plugins, open the plugin installer and click 'update plugins'. Updated plugins should update and then re-enable themselves.");

        public static string ExplainerApiBumpLine4 => Loc.Localize("ChangelogWindowExplainerApiBumpLine4", "Please keep in mind that not all of your plugins may already be updated for the new version.");

        public static string ExplainerApiBumpLine5 => Loc.Localize("ChangelogWindowExplainerApiBumpLine5", "If some plugins are displayed with a red cross in the 'Installed Plugins' tab, they may not yet be available.");

        public static string ActionEnableAutoUpdates => Loc.Localize("ChangelogWindowActionEnableAutoUpdates", "Enable auto-updates");

        public static string ActionDisableAutoUpdates => Loc.Localize("ChangelogWindowActionDisableAutoUpdates", "Disable auto-updates");

        public static string LinksLine1 => Loc.Localize("ChangelogWindowLinksLine1", "If you note any issues or need help, please check the FAQ, and reach out on our Discord if you need help.");

        public static string LinksLine2 => Loc.Localize("ChangelogWindowLinksLine2", "Enjoy your time with the game and Dalamud!");

        public static string ActionOpenPluginInstaller => Loc.Localize("ChangelogWindowActionOpenPluginInstaller", "Open Plugin Installer");

        public static string ActionLinkFaq => Loc.Localize("ChangelogWindowActionLinkFaq", "See the FAQ");

        public static string ActionLinkDiscord => Loc.Localize("ChangelogWindowActionLinkDiscord", "Join our Discord server");

        public static string ActionLinkSupport => Loc.Localize("ChangelogWindowActionLinkSupport", "Support what we care about");

        public static string ActionClose => Loc.Localize("ChangelogWindowActionClose", "Close");

        public static string ActionCloseHint => Loc.Localize("ChangelogWindowActionCloseHint", "I don't care about this");
    }
}
