using System.IO;
using System.Linq;
using System.Numerics;

using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState;
using Dalamud.Game.NativeUi;
using Dalamud.Game.NativeWrapper;
using Dalamud.NativeUi.BaseTypes.Addon;
using Dalamud.NativeUi.Nodes;
using Dalamud.Plugin.SelfTest;

using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

using Serilog;

namespace Dalamud.Interface.Internal.Windows.SelfTest.Steps;

/// <summary>
/// Tests for native overlays.
/// </summary>
internal class NativeOverlaySelfTestStep : ISelfTestStep
{
    private const int DepthLayer = 6;

    private LogoOverlayNode? node;

    /// <inheritdoc/>
    public string Name => "Test Native Overlay";

    /// <inheritdoc/>
    public SelfTestStepResult RunStep()
    {
        if (this.node is null)
        {
            if (!Service<ClientState>.Get().IsLoggedIn)
                return SelfTestStepResult.NotRan;

            if (!HasOverlayPerLayer())
                return SelfTestStepResult.Fail;

            this.node = new LogoOverlayNode();
            Service<NativeOverlay>.Get().AddNode(this.node, DepthLayer);
        }

        ImGui.Text("Is the overlay visible?"u8);

        if (ImGui.Button("Yes"u8))
            return SelfTestStepResult.Pass;

        ImGui.SameLine();

        if (ImGui.Button("No"u8))
            return SelfTestStepResult.Fail;

        return SelfTestStepResult.Waiting;
    }

    /// <inheritdoc/>
    public void CleanUp()
    {
        if (this.node is null)
            return;

        Service<NativeOverlay>.Get().RemoveNode(this.node, DepthLayer);

        this.node.Dispose();
        this.node = null;
    }

    private static unsafe bool HasOverlayPerLayer()
    {
        var layerCount = RaptureAtkUnitManager.Instance()->DepthLayers.Length;
        var overlayCount = NativeAddon.CreatedAddons.Count(addon => addon is OverlayAddon);

        if (overlayCount == layerCount)
            return true;

        Log.Error("Expected {LayerCount} open overlay addons, found {OverlayCount}. Need to update constant in NativeOverlay", layerCount, overlayCount);
        return false;
    }

    private sealed class LogoOverlayNode : IOverlayNode, IDisposable
    {
        private const float DegreesPerUpdate = 2.5f;

        private static readonly Vector2 LogoSize = new(128.0f);

        private readonly ImGuiImageNode imageNode;

        public unsafe LogoOverlayNode()
        {
            var screenSize = (Vector2)AtkStage.Instance()->ScreenSize;

            this.imageNode = new ImGuiImageNode
            {
                TexturePath = Path.Combine(Service<Dalamud>.Get().AssetDirectory.FullName, "UIRes", "logo.png"),
                FitTexture = true,
                Size = LogoSize,
                Origin = LogoSize / 2.0f,
                Position = (screenSize - LogoSize) / 2.0f,
            };
        }

        public nint NodePointer => this.imageNode;

        public unsafe void PerformAttach(AtkUnitBasePtr atkUnitBase)
            => this.imageNode.AttachNode(atkUnitBase.Struct);

        public void PerformDetach(AtkUnitBasePtr atkUnitBase)
            => this.imageNode.DetachNode();

        public void Update()
            => this.imageNode.RotationDegrees += DegreesPerUpdate;

        public void Dispose()
            => this.imageNode.Dispose();
    }
}
