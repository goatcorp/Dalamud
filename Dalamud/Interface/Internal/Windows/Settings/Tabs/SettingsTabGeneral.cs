using System.Diagnostics.CodeAnalysis;

using CheapLoc;

using Dalamud.Game.Text;
using Dalamud.Interface.Internal.Windows.Settings.Widgets;
using Dalamud.Plugin.Internal.Types;
using Dalamud.Utility.Internal;

namespace Dalamud.Interface.Internal.Windows.Settings.Tabs;

[SuppressMessage("StyleCop.CSharp.DocumentationRules", "SA1600:Elements should be documented", Justification = "Internals")]
internal sealed class SettingsTabGeneral : SettingsTab
{
    public override string Title => Loc.Localize("DalamudSettingsGeneral", "General");

    public override SettingsOpenKind Kind => SettingsOpenKind.General;

    public override SettingsEntry[] Entries { get; } =
    [
        new LanguageChooserSettingsEntry(),

        new GapSettingsEntry(5),

        new EnumSettingsEntry<XivChatType>(
            LazyLoc.Localize("DalamudSettingsChannel", "Dalamud Chat Channel"),
            LazyLoc.Localize("DalamudSettingsChannelHint", "Select the chat channel that is to be used for general Dalamud messages."),
            c => c.GeneralChatType,
            (v, c) => c.GeneralChatType = v,
            warning: v =>
            {
                // TODO: Maybe actually implement UI for the validity check...
                if (v == XivChatType.None)
                    return Loc.Localize("DalamudSettingsChannelNone", "Do not pick \"None\".");

                return null;
            },
            fallbackValue: XivChatType.Debug),

        new GapSettingsEntry(5),

        new SettingsEntry<bool>(
            LazyLoc.Localize("DalamudSettingsWaitForPluginsOnStartup", "Wait for plugins before game loads"),
            LazyLoc.Localize("DalamudSettingsWaitForPluginsOnStartupHint", "Do not let the game load, until plugins are loaded."),
            c => c.IsResumeGameAfterPluginLoad,
            (v, c) => c.IsResumeGameAfterPluginLoad = v),

        new SettingsEntry<bool>(
            LazyLoc.Localize("DalamudSettingsFlash", "Flash FFXIV window on duty pop"),
            LazyLoc.Localize("DalamudSettingsFlashHint", "Flash the FFXIV window in your task bar when a duty is ready."),
            c => c.DutyFinderTaskbarFlash,
            (v, c) => c.DutyFinderTaskbarFlash = v),

        new SettingsEntry<bool>(
            LazyLoc.Localize("DalamudSettingsDutyFinderMessage", "Chatlog message on duty pop"),
            LazyLoc.Localize("DalamudSettingsDutyFinderMessageHint", "Send a message in FFXIV chat when a duty is ready."),
            c => c.DutyFinderChatMessage,
            (v, c) => c.DutyFinderChatMessage = v),

        new SettingsEntry<bool>(
            LazyLoc.Localize("DalamudSettingsPrintDalamudWelcomeMsg", "Display Dalamud's welcome message"),
            LazyLoc.Localize("DalamudSettingsPrintDalamudWelcomeMsgHint", "Display Dalamud's welcome message in FFXIV chat when logging in with a character."),
            c => c.PrintDalamudWelcomeMsg,
            (v, c) => c.PrintDalamudWelcomeMsg = v),

        new SettingsEntry<bool>(
            LazyLoc.Localize("DalamudSettingsPrintPluginsWelcomeMsg", "Display loaded plugins in the welcome message"),
            LazyLoc.Localize("DalamudSettingsPrintPluginsWelcomeMsgHint", "Display loaded plugins in FFXIV chat when logging in with a character."),
            c => c.PrintPluginsWelcomeMsg,
            (v, c) => c.PrintPluginsWelcomeMsg = v),

        new SettingsEntry<bool>(
            LazyLoc.Localize("DalamudSettingsSystemMenu", "Dalamud buttons in system menu"),
            LazyLoc.Localize("DalamudSettingsSystemMenuMsgHint", "Add buttons for Dalamud plugins and settings to the system menu. You may have to restart the game for this setting to take effect."),
            c => c.DoButtonsSystemMenu,
            (v, c) => c.DoButtonsSystemMenu = v),

        new SettingsEntry<bool>(
            LazyLoc.Localize("DalamudSettingsUpdateDisabledPluginsOnManualUpdate", "Update disabled plugins"),
            LazyLoc.Localize("DalamudUpdateDisabledPluginsOnManualUpdateHint", "Include disabled plugins when manually updating plugins from the installer."),
            c => c.UpdateDisabledPluginsOnManualUpdate,
            (v, c) => c.UpdateDisabledPluginsOnManualUpdate = v),

        new GapSettingsEntry(5),

        new SettingsEntry<bool>(
            LazyLoc.Localize("DalamudSettingDoMbCollect", "Anonymously upload market board data"),
            LazyLoc.Localize("DalamudSettingDoMbCollectHint", "Anonymously provide data about in-game economics to Universalis when browsing the market board. This data can't be tied to you in any way and everyone benefits!"),
            c => c.IsMbCollect,
            (v, c) => c.IsMbCollect = v),

        new GapSettingsEntry(5),

        new SliderSettingsEntry<AIUsageCode>(
            LazyLoc.Localize("DalamudSettingsAIFilter", "AI Filtering Level"),
            LazyLoc.Localize("DalamudSettingsAIFilterHint", "Select the level of AI usage in a verified plugin that should be hidden. All verified plugins are subject to Dalamud's AI Usage Policy.\n" +
                "Note: Custom repository plugins may not report their AI usage accurately."),
            c => c.AIFilterLevelPreference ?? AIUsageCode.None,
            (v, c) => c.AIFilterLevelPreference = v,
            fallbackValue: AIUsageCode.None)
        {
            FriendlyEnumNameGetter = x => x switch
            {
                AIUsageCode.None => "Disabled",
                AIUsageCode.Hint => "Hint",
                AIUsageCode.Assist => "Assist",
                AIUsageCode.Pair => "Pair",
                AIUsageCode.Copilot => "Copilot",
                AIUsageCode.Auto => "All",
                _ => "<invalid>",
            },
            FriendlyEnumDescriptionGetter = x => x switch
            {
                AIUsageCode.None => LazyLoc.Localize("DalamudSettingsAIPreference_None", "No plugins are hidden.").ToString(),
                AIUsageCode.Hint => LazyLoc.Localize("DalamudSettingsAIPreference_Hint", "AI autocomplete or inline suggestions only. The human writes all code; AI occasionally completes a line or block.").ToString(),
                AIUsageCode.Assist => LazyLoc.Localize("DalamudSettingsAIPreference_Assist", "Human-led. AI is used on demand for specific tasks (generating a function, explaining code, drafting a test) but does not drive the work.").ToString(),
                AIUsageCode.Pair => LazyLoc.Localize("DalamudSettingsAIPreference_Pair", "Active human-AI collaboration throughout. Contribution is roughly equal.").ToString(),
                AIUsageCode.Copilot => LazyLoc.Localize("DalamudSettingsAIPreference_Copilot", "AI implements while the human plans and reviews. The human defines what to build and validates the output, but the AI does most of the writing.").ToString(),
                AIUsageCode.Auto => LazyLoc.Localize("DalamudSettingsAIPreference_All", "All plugins using AI are hidden. Verified plugins are required to disclose AI usage above the \"Hint\" standard.").ToString(),
                _ => "<invalid>",
            },
        },

        new SettingsEntry<bool>(
            LazyLoc.Localize("DalamudSettingsAIFilterAssets", "Filter generated assets"),
            LazyLoc.Localize("DalamudSettingsAIFilterAssetsHint", "Hide plugins that indicate they use assets generated by AI tools."),
            c => c.AIFilterAssets,
            (v, c) => c.AIFilterAssets = v),

        new SettingsEntry<bool>(
            LazyLoc.Localize("DalamudSettingsAIFilterSearch", "Apply filter while searching"),
            LazyLoc.Localize("DalamudSettingsAIFilterSearchHint", "By default, plugins hidden by your AI preferences will appear (but greyed out) if explicitly searched for. Toggle this to filter plugins from search results, too."),
            c => c.AIFilterFromSearch,
            (v, c) => c.AIFilterFromSearch = v)
    ];
}
