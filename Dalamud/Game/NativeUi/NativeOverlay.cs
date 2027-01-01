using System.Collections.Generic;
using System.Linq;

using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Hooking;
using Dalamud.IoC;
using Dalamud.IoC.Internal;
using Dalamud.Logging.Internal;
using Dalamud.NativeUi.BaseTypes.Addon;
using Dalamud.Plugin.Services;
using Dalamud.Utility;

using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace Dalamud.Game.NativeUi;

/// <summary>
/// Service api implementation providing devs with access to managing native ui elements in overlay addons.
/// </summary>
[ServiceManager.EarlyLoadedService]
internal sealed unsafe class NativeOverlay : IInternalDisposableService, INativeOverlayProvider
{
    // Need to know this before the game creates RaptureAtkUnitManager, so hardcoded here.
    // TODO: Maybe CS could expose the length of fixed size arrays ahead of time
    private const int DepthLayerCount = 13;

    private static readonly ModuleLog Log = ModuleLog.Create<NativeOverlay>();

    [ServiceManager.ServiceDependency]
    private readonly AddonLifecycle addonLifecycle = Service<AddonLifecycle>.Get();

    [ServiceManager.ServiceDependency]
    private readonly Framework frameworkService = Service<Framework>.Get();

    private readonly Dictionary<int, OverlayAddon> overlayAddons = [];

    private readonly AddonLifecycleEventListener? addonNameplateSetupListener;
    private readonly AddonLifecycleEventListener? addonNameplateFinalizeListener;

    private readonly Hook<AtkUnitBase.Delegates.FireCallback>? fireCallbackHook;

    [ServiceManager.ServiceConstructor]
    private NativeOverlay()
    {
        this.fireCallbackHook = Hook<AtkUnitBase.Delegates.FireCallback>.FromAddress(AtkUnitBase.Addresses.FireCallback.Value, this.OnFireCallback);
        // this.fireCallbackHook.Enable(); // Disabled for now, this will need to be enabled if dalamud creates any normal Native UI windows (non-overlay).

        this.AllocateAddons();

        this.addonNameplateSetupListener = new AddonLifecycleEventListener(AddonEvent.PostSetup, "NamePlate", this.OnNameplateSetup);
        this.addonNameplateFinalizeListener = new AddonLifecycleEventListener(AddonEvent.PreFinalize, "NamePlate", this.OnNameplateFinalize);

        this.addonLifecycle.RegisterListener(this.addonNameplateSetupListener);
        this.addonLifecycle.RegisterListener(this.addonNameplateFinalizeListener);

        // If dalamud is injected after login, open overlays asap.
        var unitManager = RaptureAtkUnitManager.Instance();
        if (unitManager is not null)
        {
            if (unitManager->GetAddonByName("NamePlate"u8) is not null)
            {
                Service<Framework>.Get().RunOnFrameworkThread(this.OpenAllOverlays);
            }
        }
    }

    /// <inheritdoc/>
    void IInternalDisposableService.DisposeService()
    {
        this.fireCallbackHook?.Dispose();

        this.addonLifecycle.UnregisterListener(this.addonNameplateSetupListener);
        this.addonLifecycle.UnregisterListener(this.addonNameplateFinalizeListener);

        this.frameworkService.RunOnFrameworkThread(() =>
        {
            foreach (var (_, addon) in this.overlayAddons)
            {
                addon.Dispose();
            }
        });
    }

    /// <inheritdoc/>
    public void AddNode(IOverlayNode node, int depthLayer)
    {
        AssertValidDepthLayer(depthLayer);

        if (node.GetAsAtkResNode() is null) return;

        ThreadSafety.AssertMainThread();

        if (this.overlayAddons.TryGetValue(depthLayer, out var addon))
        {
            addon.AttachNode(node);
        }
    }

    /// <inheritdoc/>
    public void RemoveNode(IOverlayNode node, int depthLayer)
    {
        AssertValidDepthLayer(depthLayer);

        ThreadSafety.AssertMainThread();

        if (this.overlayAddons.TryGetValue(depthLayer, out var addon))
        {
            addon.DetachNode(node);
        }
    }

    /// <summary>
    /// Throws if the provided depth layer is invalid.
    /// </summary>
    /// <param name="depthLayer">The depth layer to check.</param>
    internal static void AssertValidDepthLayer(int depthLayer)
    {
        if (depthLayer is < 0 or >= DepthLayerCount)
        {
            throw new ArgumentOutOfRangeException(nameof(depthLayer), "Attempted to use an invalid depth layer value for INativeOverlay Service.");
        }
    }

    private void OnNameplateSetup(AddonEvent type, AddonArgs args)
    {
        this.OpenAllOverlays();
    }

    private void OnNameplateFinalize(AddonEvent type, AddonArgs args)
    {
        foreach (var (_, addon) in this.overlayAddons)
        {
            addon.Close();
        }
    }

    // Allocate all addons upon service construction.
    private void AllocateAddons()
    {
        foreach (var index in Enumerable.Range(0, DepthLayerCount))
        {
            var newAddon = new OverlayAddon
            {
                InternalName = $"_DalamudOverlay_Layer{index}",
                Title = "Dalamud Overlay Addon",
                Subtitle = $"Layer {index}",
                DepthLayer = index + 1,
            };

            this.overlayAddons.Add(index, newAddon);
        }
    }

    private void OpenAllOverlays()
    {
        foreach (var (_, addon) in this.overlayAddons)
        {
            addon.Size = AtkStage.Instance()->ScreenSize;
            addon.Open();
        }
    }

    // This hook is invoked when the user presses ESC with no windows focused, normally this would cause any open AtkUnitBase's to be closed
    // But this doesn't get forwarded to custom addons, so we have to do it here. Devs can use RespectCloseAll to disable this behavior,
    // However this should generally be discouraged, unless the dev has a good reason to ignore the standard close behavior.
    private bool OnFireCallback(AtkUnitBase* thisPtr, uint valueCount, AtkValue* values, bool close)
    {
        try
        {
            foreach (var addon in NativeAddon.CreatedAddons)
            {
                if (addon == thisPtr && close && addon is { RespectCloseAll: true, IsOverlayAddon: false })
                {
                    addon.Close();
                    return true;
                }
            }
        }
        catch (Exception e)
        {
            Log.Error(e, "Exception handling OnFireCallback.");
        }

        return this.fireCallbackHook!.Original(thisPtr, valueCount, values, close);
    }
}

/// <summary>
/// Plugin scoped version of NativeOverlay.
/// </summary>
[PluginInterface]
[ServiceManager.ScopedService]
#pragma warning disable SA1015
[ResolveVia<INativeOverlayProvider>]
#pragma warning restore SA1015
internal class NativeOverlayPluginScoped : IInternalDisposableService, INativeOverlayProvider
{
    [ServiceManager.ServiceDependency]
    private readonly NativeOverlay nativeOverlayService = Service<NativeOverlay>.Get();

    [ServiceManager.ServiceDependency]
    private readonly Framework frameworkService = Service<Framework>.Get();

    private readonly Dictionary<int, List<IOverlayNode>> attachedNodes = [];

    /// <inheritdoc/>
    void IInternalDisposableService.DisposeService()
    {
        this.frameworkService.RunOnFrameworkThread(() =>
        {
            foreach (var (layer, nodeList) in this.attachedNodes)
            {
                foreach (var node in nodeList)
                {
                    this.nativeOverlayService.RemoveNode(node, layer);
                }
            }
        }).Wait();
    }

    /// <inheritdoc/>
    public void AddNode(IOverlayNode node, int depthLayer)
    {
        NativeOverlay.AssertValidDepthLayer(depthLayer);
        ThreadSafety.AssertMainThread();

        this.nativeOverlayService.AddNode(node, depthLayer);

        // Probably unnecessary, but IDE complains that attachedNodes is unused if it's not here.
        this.attachedNodes.TryAdd(depthLayer, []);

        this.attachedNodes[depthLayer].Add(node);
    }

    /// <inheritdoc/>
    public void RemoveNode(IOverlayNode node, int depthLayer)
    {
        NativeOverlay.AssertValidDepthLayer(depthLayer);
        ThreadSafety.AssertMainThread();

        if (this.attachedNodes.TryGetValue(depthLayer, out var nodes) && nodes.Contains(node))
        {
            this.nativeOverlayService.RemoveNode(node, depthLayer);
            nodes.Remove(node);
        }
    }
}
