using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

using Dalamud.Configuration.Internal;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Tooltip.Classes;
using Dalamud.Game.Tooltip.Nodes;
using Dalamud.Game.Tooltip.TooltipArgTypes;
using Dalamud.IoC;
using Dalamud.IoC.Internal;
using Dalamud.Logging.Internal;
using Dalamud.NativeUi.BaseTypes.Node;
using Dalamud.NativeUi.Enums;
using Dalamud.Plugin.Internal.Types;
using Dalamud.Plugin.Services;

using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Dalamud.Game.Tooltip;

/// <summary>
/// This class provides events for in-game addon lifecycles.
/// </summary>
[ServiceManager.EarlyLoadedService]
internal class Tooltip : IInternalDisposableService
{
    private const string ItemDetailAddonName = "ItemDetail";

    // TODO Move to CS
    private const int HintOffsetField = 0x390;
    private const short DefaultHintOffset = -14;

    private static readonly ModuleLog Log = ModuleLog.Create<Tooltip>();

    [ServiceManager.ServiceDependency]
    private readonly Framework framework = Service<Framework>.Get();

    [ServiceManager.ServiceDependency]
    private readonly AddonLifecycle addonLifecycle = Service<AddonLifecycle>.Get();

    [ServiceManager.ServiceDependency]
    private readonly DalamudConfiguration dalamudConfiguration = Service<DalamudConfiguration>.Get();

    private readonly AddonLifecycleEventListener preRequestedUpdateListener;
    private readonly AddonLifecycleEventListener postRequestedUpdateListener;

    /// <summary>
    /// Represents a dictionary tooltip args that have completed their delegate callbacks,
    /// and are pending node construction and lay-outing.
    /// This should be empty except after Pre-RequestedUpdate and before Post-RequestedUpdate.
    /// </summary>
    private readonly Dictionary<TooltipType, List<PluginTooltipInfo>> newTooltipNodes = [];
    private readonly List<NodeBase> attachedNodes = [];
    private readonly Lock listenerLock = new();

    [ServiceManager.ServiceConstructor]
    private Tooltip()
    {
        this.preRequestedUpdateListener = new AddonLifecycleEventListener(AddonEvent.PreRequestedUpdate, ItemDetailAddonName, this.OnItemDetailPreRequestedUpdate);
        this.postRequestedUpdateListener = new AddonLifecycleEventListener(AddonEvent.PostRequestedUpdate, ItemDetailAddonName, this.OnItemDetailPostRequestedUpdate);

        this.addonLifecycle.RegisterListener(this.preRequestedUpdateListener);
        this.addonLifecycle.RegisterListener(this.postRequestedUpdateListener);
    }

    /// <summary>
    /// Gets a snapshot of all active tooltip listeners.
    /// </summary>
    internal ImmutableList<TooltipEventListener> EventListeners { get; private set; } = [];

    /// <inheritdoc/>
    public void DisposeService()
    {
        this.addonLifecycle.UnregisterListener(this.preRequestedUpdateListener);
        this.addonLifecycle.UnregisterListener(this.postRequestedUpdateListener);

        this.framework.RunOnFrameworkThread(this.RemoveAttachedNodes).Wait();
    }

    /// <summary>
    /// Registers a tooltip listener. Can be called from any thread.
    /// </summary>
    /// <param name="listener">The listener to register.</param>
    internal void RegisterListener(TooltipEventListener listener)
    {
        using var scope = this.listenerLock.EnterScope();

        this.EventListeners = this.EventListeners.Add(listener);
    }

    /// <summary>
    /// Unregisters a tooltip listener. Can be called from any thread and from within a listener.
    /// </summary>
    /// <param name="listener">The listener to unregister.</param>
    internal void UnregisterListener(TooltipEventListener listener)
    {
        listener.IsRequestedToClear = true;

        using var scope = this.listenerLock.EnterScope();

        this.EventListeners = this.EventListeners.Remove(listener);
    }

    /// <summary>
    /// Checks the number array data provided by RequestedUpdateArgs to determine if this event is part of a rebuild.
    /// </summary>
    /// <param name="requestedUpdateArgs">Arg data.</param>
    /// <returns>True if the addon is requesting a layout rebuild.</returns>
    private static unsafe bool ShouldSkipUpdate(AddonRequestedUpdateArgs requestedUpdateArgs)
    {
        var numberArrays = (NumberArrayData**)requestedUpdateArgs.NumberArrayData;
        if (numberArrays == null)
        {
            return true;
        }

        var itemDetailNumberArray = numberArrays[(int)NumberArrayType.ItemDetail];
        if (itemDetailNumberArray == null)
        {
            return true;
        }

        if (itemDetailNumberArray->IntArray[0] is 0)
        {
            return true; // An item has not been populated, so the addon is setting up for the first time.
        }

        // IntArray index 3 represents a dirty or is rebuilding flag that the game checks
        // before calling 'GenerateTooltip', this prevents processing tooltip twice in a row for the same tooltip.
        var isRebuilding = itemDetailNumberArray->IntArray[3];

        return isRebuilding is 0;
    }

    private static unsafe void ResetHintOffset()
    {
        var unitManager = RaptureAtkUnitManager.Instance();
        if (unitManager is null)
        {
            return;
        }

        var addon = unitManager->GetAddonByName(ItemDetailAddonName);
        if (addon is null)
        {
            return;
        }

        Marshal.WriteInt16((nint)addon, HintOffsetField, DefaultHintOffset);
    }

    private void RemoveAttachedNodes()
    {
        if (this.attachedNodes.Count is 0)
        {
            return;
        }

        foreach (var node in this.attachedNodes)
        {
            node.Dispose();
        }

        this.attachedNodes.Clear();

        ResetHintOffset();
    }

    private unsafe void OnItemDetailPreRequestedUpdate(AddonEvent type, AddonArgs args)
    {
        if (args is not AddonRequestedUpdateArgs requestedUpdateArgs)
        {
            return; // Shouldn't be possible.
        }

        if (ShouldSkipUpdate(requestedUpdateArgs))
        {
            return; // This update isn't part of a tooltip rebuild, we should ignore it.
        }

        // Remove any left-over nodes, we are about to completely rebuild the tooltip including new nodes.
        foreach (var node in this.attachedNodes)
        {
            node.Dispose();
        }

        this.attachedNodes.Clear();

        var heightChange = 0;

        // For each listener, build that listeners args object, call
        foreach (var listener in this.EventListeners)
        {
            if (listener.TooltipType is not TooltipType.Item || listener.IsRequestedToClear)
            {
                continue;
            }

            // If ignored don't allow any modifications from this plugin.
            if (this.dalamudConfiguration.TooltipIgnore.Contains(listener.SourceInternalName))
            {
                continue;
            }

            // If dalamud configuration has never seen a tooltip from this plugin before, add it.
            if (!this.dalamudConfiguration.TooltipOrder.Contains(listener.SourceInternalName))
            {
                this.dalamudConfiguration.TooltipOrder.Add(listener.SourceInternalName);
            }

            // Generate a new tooltip entry for each listener, they will edit it, and may set custom ui elements.
            var newTooltipData = new ItemTooltipArgs
            {
                AddonPointer = args.Addon,
                NumberArrayDataPointer = (NumberArrayData**)requestedUpdateArgs.NumberArrayData,
                StringArrayDataRoot = (StringArrayData**)requestedUpdateArgs.StringArrayData,
                SourcePluginName = listener.SourcePluginName,
            };

            CustomTooltipNode? builtNode = null;

            // Catch exceptions in case someone does a silly and throws an exception in their handler.
            try
            {
                listener.ListenerDelegate(TooltipType.Item, newTooltipData);
                builtNode = newTooltipData.BuildTooltipNode();
            }
            catch (Exception e)
            {
                Log.Error(e, "Exception during ITooltip Listener Invoke.");
            }

            // If it's not null, then this args object want's a custom tooltip node.
            if (builtNode is not null)
            {
                // Due to game limitation, the backing panel for the tooltip is limited to a min height of 96px.
                // If plugins want smaller tooltips, they should edit the native tooltip itself instead.
                builtNode.Height = MathF.Max(builtNode.Height, 96.0f);

                var tooltipNodeInfo = new PluginTooltipInfo
                {
                    SourcePluginName = listener.SourcePluginName,
                    SourceInternalName = listener.SourceInternalName,
                    TooltipNode = builtNode,
                };

                heightChange += (ushort)(tooltipNodeInfo.TooltipNode.Height - 4);

                this.newTooltipNodes.TryAdd(TooltipType.Item, []);
                this.newTooltipNodes[TooltipType.Item].Add(tooltipNodeInfo);
            }
        }

        // Offset 0x390 seems to be a value used to calculate a fixed additional offset used for the text NineGrid that shows below the tooltip.
        // We can manipulate this to make the game think the tooltip is bigger than it actually is to resize and fit out custom nodes.
        // Game uses a default value of -14, we add another -4 to squish our nodes together a little.
        Marshal.WriteInt16(args.Addon.Address, HintOffsetField, (short)(heightChange + DefaultHintOffset));
    }

    // We have to do this stuff after the game has processed RequestedUpdate, because by now the game has resized
    // and repositioned everything that we care about, in the Pre-RequestedUpdate nothing was sized or positioned yet.
    private unsafe void OnItemDetailPostRequestedUpdate(AddonEvent type, AddonArgs args)
    {
        if (args is not AddonRequestedUpdateArgs requestedUpdateArgs)
        {
            return;
        }

        if (ShouldSkipUpdate(requestedUpdateArgs))
        {
            return; // This update isn't part of a tooltip rebuild, we should ignore it.
        }

        var addonPointer = (AtkUnitBase*)args.Addon.Address;

        var yPosition = 0.0f;

        // If there are no listeners defined, we still need to populate the dictionary key.
        this.newTooltipNodes.TryAdd(TooltipType.Item, []);

        var itemTooltipEntries = this.newTooltipNodes[TooltipType.Item];

        // Map the position in the list to an index
        var orderingMap =
            this.dalamudConfiguration
                .TooltipOrder
                .Select((name, index) => (name, index))
                .ToDictionary(entry => entry.name, entry => entry.index);

        // Use those indexes to add the tooltip nodes in order.
        var orderedTooltips = itemTooltipEntries
            .OrderBy(entry => orderingMap.GetValueOrDefault(entry.SourceInternalName, int.MaxValue));

        foreach (var tooltipEntry in orderedTooltips)
        {
            var tooltipNode = tooltipEntry.TooltipNode;

            tooltipNode.Y = (addonPointer->WindowNode->Height + yPosition) - 4.0f;
            yPosition += tooltipNode.Height - 4.0f;

            tooltipNode.AttachNode(addonPointer->WindowNode, NodePosition.AfterTarget);
            this.attachedNodes.Add(tooltipNode);
        }

        this.newTooltipNodes[TooltipType.Item].Clear();
    }
}

/// <summary>
/// Plugin-scoped version of a Tooltip service.
/// </summary>
[PluginInterface]
[ServiceManager.ScopedService]
#pragma warning disable SA1015
[ResolveVia<ITooltip>]
#pragma warning restore SA1015
internal class TooltipPluginScoped : IInternalDisposableService, ITooltip
{
    /// <summary>
    /// Source name shown for listeners registered by Dalamud itself.
    /// </summary>
    internal const string InternalSourceName = "Dalamud";

    [ServiceManager.ServiceDependency]
    private readonly Tooltip tooltipService = Service<Tooltip>.Get();

    [ServiceManager.ServiceDependency]
    private readonly DalamudConfiguration configuration = Service<DalamudConfiguration>.Get();

    private readonly string sourceName;
    private readonly string sourceInternalName;
    private readonly List<TooltipEventListener> listeners = [];
    private readonly Lock listenerLock = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="TooltipPluginScoped"/> class.
    /// </summary>
    /// <param name="localPlugin">Plugin instance requesting this service, or null if used by Dalamud itself.</param>
    internal TooltipPluginScoped(LocalPlugin? localPlugin)
    {
        this.sourceName = localPlugin?.Name ?? InternalSourceName;
        this.sourceInternalName = localPlugin?.InternalName ?? InternalSourceName;
    }

    /// <inheritdoc/>
    public bool UserHidden
    {
        get => this.configuration.TooltipIgnore.Contains(this.sourceInternalName);
        set
        {
            if (value == this.UserHidden)
                return;

            var others = this.configuration.TooltipIgnore.Where(name => name != this.sourceInternalName);
            this.configuration.TooltipIgnore = value ? [.. others, this.sourceInternalName] : [.. others];
            this.configuration.QueueSave();
        }
    }

    /// <inheritdoc/>
    public void DisposeService()
        => this.RemoveListeners(_ => true);

    /// <inheritdoc/>
    public void RegisterListener(TooltipType type, ITooltip.TooltipChanged tooltipChangedDelegate)
    {
        using var scope = this.listenerLock.EnterScope();

        var newListener = new TooltipEventListener
        {
            SourcePluginName = this.sourceName,
            SourceInternalName = this.sourceInternalName,
            ListenerDelegate = tooltipChangedDelegate,
            TooltipType = type,
        };

        this.listeners.Add(newListener);
        this.tooltipService.RegisterListener(newListener);
    }

    /// <inheritdoc/>
    public void UnregisterListener(TooltipType type, ITooltip.TooltipChanged tooltipChangedDelegate)
        => this.RemoveListeners(listener => listener.TooltipType == type && listener.ListenerDelegate == tooltipChangedDelegate);

    /// <inheritdoc/>
    public void UnregisterListener(TooltipType type)
        => this.RemoveListeners(listener => listener.TooltipType == type);

    /// <inheritdoc/>
    public void UnregisterListener(ITooltip.TooltipChanged tooltipChangedDelegate)
        => this.RemoveListeners(listener => listener.ListenerDelegate == tooltipChangedDelegate);

    /// <inheritdoc/>
    public void UnregisterListener(params ITooltip.TooltipChanged[] delegates)
    {
        foreach (var listener in delegates)
        {
            this.UnregisterListener(listener);
        }
    }

    private void RemoveListeners(Predicate<TooltipEventListener> match)
    {
        using var scope = this.listenerLock.EnterScope();

        foreach (var listener in this.listeners.FindAll(match))
        {
            this.tooltipService.UnregisterListener(listener);
            this.listeners.Remove(listener);
        }
    }
}
