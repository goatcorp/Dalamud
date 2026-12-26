using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;

using Dalamud.Bindings.ImGui;
using Dalamud.Configuration.Internal;
using Dalamud.Game.Gui;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Tooltip;
using Dalamud.Game.Tooltip.Classes;
using Dalamud.Game.Tooltip.StyleOptions;
using Dalamud.Game.Tooltip.TooltipArgTypes;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.Internal;
using Dalamud.Logging.Internal;
using Dalamud.Plugin.SelfTest;
using Dalamud.Plugin.Services;
using Dalamud.Utility;

using Lumina.Text.ReadOnly;

using static Dalamud.Interface.Internal.Windows.SelfTest.SelfTestUtil;

namespace Dalamud.Interface.Internal.Windows.SelfTest.Steps;

/// <summary>
/// Tests for the tooltip service.
/// </summary>
internal class TooltipSelfTestStep : ISelfTestStep
{
    private const uint NormalItemId = 24002;
    private const uint HqItemId = 31861;
    private const uint CollectibleItemId = 36299;
    private const uint EventItemId = 2003363;

    private const uint TestIconId = 5;
    private const int TestSpiritbond = 25;
    private const int TestCondition = 75;

    private static readonly ModuleLog Log = ModuleLog.Create<TooltipSelfTestStep>();

    private static readonly Vector2 ImageSize = new(64.0f);
    private static readonly Vector4 Red = new(1.0f, 0.0f, 0.0f, 1.0f);
    private static readonly Vector4 Blue = new(0.0f, 0.0f, 1.0f, 1.0f);

    private static readonly PropertyInfo[] StringProperties = GetProperties<ReadOnlySeString>();
    private static readonly PropertyInfo[] StringArrayProperties = GetProperties<StringArrayHelper>();

    private readonly List<TooltipPluginScoped> scopedInstances = [];

    private SubStep currentSubStep;
    private SubStepState state;

    private enum SubStep
    {
        CheckNormalItem,
        CheckHqItem,
        CheckCollectible,
        CheckEventItem,
        AddEntries,
        EditValues,
        Unregister,
        UnregisterInCallback,
        HideByUser,
        Done,
    }

    private enum SubStepState
    {
        NotStarted,
        WaitingForHover,
        WaitingForNextListener,
        Hovered,
        Failed,
    }

    /// <inheritdoc/>
    public string Name => "Test Tooltip";

    /// <inheritdoc/>
    public SelfTestStepResult RunStep()
    {
        ImGui.Text(this.currentSubStep.ToString());

        if (this.currentSubStep is SubStep.Done)
            return SelfTestStepResult.Pass;

        switch (this.state)
        {
            case SubStepState.NotStarted:
                this.state = SubStepState.WaitingForHover;
                this.StartSubStep();
                return SelfTestStepResult.Waiting;

            case SubStepState.WaitingForHover:
                ImGui.Text("Hover the item printed to the chat."u8);

                if (this.currentSubStep is SubStep.HideByUser && Service<GameGui>.Get().HoveredItem == NormalItemId)
                    this.MarkHovered();

                return SelfTestStepResult.Waiting;

            case SubStepState.WaitingForNextListener:
                Log.Error("Unregistering a listener in its own callback prevented the next listener from running");
                return SelfTestStepResult.Fail;

            case SubStepState.Hovered:
                return this.ConfirmSubStep();

            case SubStepState.Failed:
                return SelfTestStepResult.Fail;

            default:
                throw new ArgumentOutOfRangeException();
        }
    }

    /// <inheritdoc/>
    public void CleanUp()
    {
        this.DisposeScopes();

        this.currentSubStep = SubStep.CheckNormalItem;
        this.state = SubStepState.NotStarted;

        var configuration = Service<DalamudConfiguration>.Get();
        if (configuration.TooltipOrder.Remove(TooltipPluginScoped.InternalSourceName))
            configuration.QueueSave();
    }

    private static PropertyInfo[] GetProperties<T>()
        => typeof(ItemTooltipArgs).GetProperties().Where(property => property.PropertyType == typeof(T)).ToArray();

    private static void PrintItem(uint itemId, ItemKind kind)
        => Service<ChatGui>.Get().Print(SeString.CreateItemLink(itemId, kind));

    private static void CheckItem(ItemTooltipArgs args, uint itemId, ItemKind kind)
    {
        var isEventItem = kind is ItemKind.EventItem;
        uint? expectedItemRow = isEventItem ? null : itemId;
        uint? expectedEventItemRow = isEventItem ? itemId : null;

        CheckEqual(false, args.AddonPointer.IsNull);
        CheckEqual(false, args.ItemNameString.IsEmpty);

        CheckEqual(itemId, args.ItemBaseId);
        CheckEqual(kind, args.ItemKind);
        CheckEqual(!isEventItem, args.IsItem);
        CheckEqual(isEventItem, args.IsEventItem);

        CheckEqual(itemId, args.ItemReference.RowId);
        CheckEqual(expectedItemRow, args.Item?.RowId);
        CheckEqual(expectedEventItemRow, args.EventItem?.RowId);
    }

    private static void AddText(ItemTooltipArgs args)
    {
        args.AddText("Default text");

        foreach (var fontType in Enum.GetValues<FontType>())
        {
            args.AddText($"{fontType} 123", new TextOptions { FontType = fontType });
        }

        foreach (var alignment in Enum.GetValues<AlignmentType>())
        {
            args.AddText(alignment.ToString(), new TextOptions { TextAlignment = alignment });
        }

        args.AddText("Crazy long very long oh so long text with all sorts of formatting that will wrap", new TextOptions
        {
            TextColor = Red,
            TextOutlineColor = Blue,
            TextFlags = TextFlags.WordWrap | TextFlags.MultiLine | TextFlags.Italic | TextFlags.Edge,
            TextSize = 18,
            LineSpacing = 24,
            CharacterSpacing = 2,
        });
    }

    private static void AddImages(ItemTooltipArgs args)
    {
        var filePath = Path.Combine(Service<Dalamud>.Get().AssetDirectory.FullName, "UIRes", "logo.png");
        var gamePath = Service<TextureManager>.Get().GetIconPath(new GameIconLookup(TestIconId, hiRes: false));

        args.AddImage(filePath, ImageSize);
        args.AddImage(filePath, ImageSize, new ImageOptions { Color = Red });
        args.AddImage(gamePath, ImageSize);
    }

    private static void AddIcons(ItemTooltipArgs args)
    {
        args.AddIconImage(TestIconId, ImageSize);
        args.AddIconImage(TestIconId, ImageSize, new ImageOptions { Color = Red });
    }

    private static void EditNumbers(ItemTooltipArgs args)
    {
        args.IconId = TestIconId;
        args.Spiritbond = TestSpiritbond;
        args.Condition = TestCondition;

        CheckOutOfRange(() => args.IconId = 0);

        CheckEqual(TestIconId, args.IconId);
        CheckEqual(TestSpiritbond, args.Spiritbond);
        CheckEqual(TestCondition, args.Condition);
    }

    private static void EditStrings(ItemTooltipArgs args)
    {
        foreach (var property in StringProperties)
        {
            property.SetValue(args, (ReadOnlySeString)property.Name);
        }

        foreach (var property in StringArrayProperties)
        {
            var strings = (StringArrayHelper)property.GetValue(args)!;

            for (var i = 0; i < strings.Length; i++)
            {
                strings[i] = GetElementName(property, i);
            }
        }
    }

    private static void CheckStrings(ItemTooltipArgs args)
    {
        foreach (var property in StringProperties)
        {
            var value = (ReadOnlySeString)property.GetValue(args)!;
            CheckEqual(property.Name, value.ExtractText());
        }

        foreach (var property in StringArrayProperties)
        {
            var strings = (StringArrayHelper)property.GetValue(args)!;
            var expected = Enumerable.Range(0, strings.Length).Select(i => GetElementName(property, i));

            CheckEqual(string.Join(", ", expected), string.Join(", ", strings.Select(value => value.ExtractText())));

            CheckOutOfRange(() => _ = strings[-1]);
            CheckOutOfRange(() => _ = strings[strings.Length]);
            CheckOutOfRange(() => strings[strings.Length] = property.Name);
        }
    }

    private static string GetElementName(PropertyInfo property, int index)
        => $"{property.Name}[{index}]";

    private void StartSubStep()
    {
        switch (this.currentSubStep)
        {
            case SubStep.CheckNormalItem:
                this.StartItemCheck(NormalItemId, ItemKind.Normal);
                break;

            case SubStep.CheckHqItem:
                this.StartItemCheck(HqItemId, ItemKind.Hq);
                break;

            case SubStep.CheckCollectible:
                this.StartItemCheck(CollectibleItemId, ItemKind.Collectible);
                break;

            case SubStep.CheckEventItem:
                this.StartItemCheck(EventItemId, ItemKind.EventItem);
                break;

            case SubStep.AddEntries:
                this.StartAddEntries();
                break;

            case SubStep.EditValues:
                this.StartEditValues();
                break;

            case SubStep.Unregister:
                this.StartUnregister();
                break;

            case SubStep.UnregisterInCallback:
                this.StartUnregisterInCallback();
                break;

            case SubStep.HideByUser:
                this.StartHideByUser();
                break;

            default:
                throw new ArgumentOutOfRangeException();
        }
    }

    private void StartItemCheck(uint itemId, ItemKind kind)
    {
        var rawItemId = ItemUtil.GetRawId(itemId, kind);

        this.CreateFakeScopedService().RegisterListener(TooltipType.Item, this.CreateListener(args =>
        {
            if (args.ItemId != rawItemId)
                return;

            CheckItem(args, itemId, kind);
            this.MarkHovered();
        }));

        PrintItem(itemId, kind);
    }

    private void StartAddEntries()
    {
        var tooltip = this.CreateFakeScopedService();

        tooltip.RegisterListener(TooltipType.Item, this.CreateListener(AddText));
        tooltip.RegisterListener(TooltipType.Item, this.CreateListener(AddImages));
        tooltip.RegisterListener(TooltipType.Item, this.CreateListener(args =>
        {
            AddIcons(args);
            this.MarkHovered();
        }));

        PrintItem(NormalItemId, ItemKind.Normal);
    }

    private void StartEditValues()
    {
        this.CreateFakeScopedService().RegisterListener(TooltipType.Item, this.CreateListener(args =>
        {
            EditNumbers(args);
            EditStrings(args);
            CheckStrings(args);
            this.MarkHovered();
        }));

        PrintItem(HqItemId, ItemKind.Hq);
    }

    private void StartUnregister()
    {
        var tooltip = this.CreateFakeScopedService();
        var typeTooltip = this.CreateFakeScopedService();
        var disposedTooltip = this.CreateFakeScopedService();

        var byTypeAndDelegate = this.CreateRemovedListener("type and delegate");
        var byDelegate = this.CreateRemovedListener("delegate");
        var firstOfMultiple = this.CreateRemovedListener("first of multiple delegates");
        var secondOfMultiple = this.CreateRemovedListener("second of multiple delegates");

        tooltip.RegisterListener(TooltipType.Item, byTypeAndDelegate);
        tooltip.RegisterListener(TooltipType.Item, byDelegate);
        tooltip.RegisterListener(TooltipType.Item, firstOfMultiple);
        tooltip.RegisterListener(TooltipType.Item, secondOfMultiple);
        typeTooltip.RegisterListener(TooltipType.Item, this.CreateRemovedListener("type"));
        disposedTooltip.RegisterListener(TooltipType.Item, this.CreateRemovedListener("dispose"));

        tooltip.RegisterListener(TooltipType.Item, this.CreateListener(_ => this.MarkHovered()));

        tooltip.UnregisterListener(TooltipType.Item, byTypeAndDelegate);
        tooltip.UnregisterListener(byDelegate);
        tooltip.UnregisterListener(firstOfMultiple, secondOfMultiple);
        typeTooltip.UnregisterListener(TooltipType.Item);
        disposedTooltip.DisposeService();

        PrintItem(NormalItemId, ItemKind.Normal);
    }

    private void StartUnregisterInCallback()
    {
        var tooltip = this.CreateFakeScopedService();

        ITooltip.TooltipChanged? selfRemoving = null;
        selfRemoving = this.CreateListener(_ =>
        {
            tooltip.UnregisterListener(selfRemoving!);
            this.state = SubStepState.WaitingForNextListener;
        });

        tooltip.RegisterListener(TooltipType.Item, selfRemoving);
        tooltip.RegisterListener(TooltipType.Item, this.CreateListener(_ => this.MarkHovered()));

        PrintItem(HqItemId, ItemKind.Hq);
    }

    private void StartHideByUser()
    {
        var tooltip = this.CreateFakeScopedService();
        var configuration = Service<DalamudConfiguration>.Get();

        CheckEqual(false, tooltip.UserHidden);

        tooltip.UserHidden = true;
        CheckEqual(true, tooltip.UserHidden);
        CheckEqual(true, configuration.TooltipIgnore.Contains(TooltipPluginScoped.InternalSourceName));

        tooltip.RegisterListener(TooltipType.Item, this.CreateListener(_ => throw new InvalidOperationException("Listener was called while hidden by the user")));

        PrintItem(NormalItemId, ItemKind.Normal);
    }

    private SelfTestStepResult ConfirmSubStep()
    {
        var question = this.currentSubStep switch
        {
            SubStep.AddEntries => "Did the tooltip have three sections with text in various styles, two logos and an icon, and two icons?",
            SubStep.EditValues => "Did the tooltip show property names and a different icon?",
            SubStep.HideByUser => "Did the tooltip look normal and is \"Dalamud\" listed but unchecked under Game Tooltips in the Dalamud settings?",
            _ => null,
        };

        if (question is null)
        {
            this.NextSubStep();
            return SelfTestStepResult.Waiting;
        }

        ImGui.TextWrapped(question);

        if (ImGui.Button("Yes"u8))
            this.NextSubStep();

        ImGui.SameLine();

        if (ImGui.Button("No"u8))
            return SelfTestStepResult.Fail;

        return SelfTestStepResult.Waiting;
    }

    private void NextSubStep()
    {
        this.DisposeScopes();

        this.currentSubStep++;
        this.state = SubStepState.NotStarted;
    }

    private void MarkHovered()
    {
        if (this.state is SubStepState.Failed)
            return;

        this.state = SubStepState.Hovered;
    }

    private ITooltip.TooltipChanged CreateRemovedListener(string removedBy)
        => this.CreateListener(_ => throw new InvalidOperationException($"Listener was called after being unregistered by {removedBy}"));

    private ITooltip.TooltipChanged CreateListener(Action<ItemTooltipArgs> callback)
        => (type, args) =>
        {
            try
            {
                CheckEqual(TooltipType.Item, type);
                CheckEqual(type, args.Type);

                callback((ItemTooltipArgs)args);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Tooltip test failed during {SubStep}", this.currentSubStep);
                this.state = SubStepState.Failed;
            }
        };

    // TODO: The tooltip singleton service can't be used directly so we just have to work around it for now, maybe
    // redo it at some point
    private TooltipPluginScoped CreateFakeScopedService()
    {
        var instance = new TooltipPluginScoped(null);
        this.scopedInstances.Add(instance);

        return instance;
    }

    private void DisposeScopes()
    {
        foreach (var instance in this.scopedInstances)
        {
            instance.UserHidden = false;
            instance.DisposeService();
        }

        this.scopedInstances.Clear();
    }
}
