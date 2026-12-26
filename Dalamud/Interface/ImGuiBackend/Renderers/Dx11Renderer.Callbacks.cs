using System.Numerics;
using System.Reflection;

using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps.Internal;
using Dalamud.Utility;

using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;

namespace Dalamud.Interface.ImGuiBackend.Renderers;

/// <summary>Captures plugin drawing on the game thread for replay on generated frames.</summary>
internal unsafe partial class Dx11Renderer
{
    // A blur must sample the current scene at its original position in the command stream.
    // Only ranges containing plugin callbacks need a layer. Bound full-resolution storage even
    // when plugins interleave arbitrary numbers of callbacks and blurs.
    private readonly CallbackLayer[] callbackLayers = new CallbackLayer[4];
    private ComPtr<ID3D11PixelShader> makeStraightShader;
    private int callbackLayerCount;
    private bool wholeFrameLayer;
    private bool callbackGeometryUploaded;
    private long retryCaptureAt;

    private enum CallbackPass
    {
        Direct,
        Capture,
        Composite,
    }

    /// <summary>
    /// Runs potentially single-use callbacks once on the game thread while the main snapshot is write-locked.
    /// Subsequent presents blend the captured pixels over each new scene.
    /// </summary>
    /// <param name="data">The main snapshot, stable through its last presentation.</param>
    public void CaptureCallbacks(ImDrawDataPtr data)
    {
        this.callbackLayerCount = 0;
        this.callbackGeometryUploaded = false;
        if (Environment.TickCount64 < this.retryCaptureAt || !data.Valid || data.DisplaySize.X <= 0 || data.DisplaySize.Y <= 0)
            return;

        var range = 0;
        var lastCapturedRange = -1;
        for (var i = 0; i < data.CmdListsCount; i++)
        {
            var commands = data.Handle->CmdLists[i]->CmdBuffer;
            foreach (ref readonly var cmd in new ReadOnlySpan<ImDrawCmd>(commands.Data, commands.Size))
            {
                if ((nint)cmd.UserCallback == (nint)CustomImDrawCallbackEnum.Blur)
                {
                    range++;
                }
                else if (range != lastCapturedRange && cmd.UserCallback != null &&
                         (nint)cmd.UserCallback != (nint)ImDrawCallbackEnum.ResetRenderState)
                {
                    if (this.callbackLayerCount == this.callbackLayers.Length)
                    {
                        // Preserve direct replay if this frame exceeds the budget, before consuming any callbacks.
                        this.callbackLayerCount = 0;
                        return;
                    }

                    lastCapturedRange = range;
                    this.callbackLayers[this.callbackLayerCount++].Range = range;
                }
            }
        }

        if (this.callbackLayerCount == 0)
            return;

        // Fall back before invoking any callbacks. Avoid retrying large allocations on every Step.
        if (!this.TryPrepareCallbackLayers(data.DisplaySize))
        {
            this.DeferCallbackCapture();
            return;
        }

        this.wholeFrameLayer = range == 0;
        this.RenderDrawDataInternal(null, null, data, false, CallbackPass.Capture);
    }

    private bool TryPrepareCallbackLayers(Vector2 displaySize)
    {
        if (this.makeStraightShader.IsEmpty())
        {
            var name = typeof(DrawListTextureWrap.Renderer).FullName!.Replace('+', '.');
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"{name}.MakeStraight.ps.bin")!;
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            fixed (byte* code = bytes)
            fixed (ID3D11PixelShader** shader = &this.makeStraightShader.GetPinnableReference())
            {
                if (this.device.Get()->CreatePixelShader(code, (nuint)bytes.Length, null, shader).FAILED)
                    return false;
            }
        }

        for (var i = 0; i < this.callbackLayerCount; i++)
        {
            if (!this.callbackLayers[i].TryEnsure(this.device, displaySize))
                return false;
        }

        return true;
    }

    private void DeferCallbackCapture()
    {
        this.ReleaseCallbackLayers();
        this.retryCaptureAt = Environment.TickCount64 + 1000;
    }

    private void ReleaseCallbackLayers()
    {
        this.callbackLayerCount = 0;
        this.retryCaptureAt = 0;
        foreach (ref var layer in this.callbackLayers.AsSpan())
            layer.Dispose();
    }

    private void CompositeLayer(ImDrawDataPtr data, ID3D11ShaderResourceView* source)
    {
        // Drawing onto transparent black accumulates premultiplied color. Convert back to straight
        // alpha for the existing ImGui blend state, without sampling or retaining the game frame.
        var ctx = this.context.Get();
        var rect = new RECT(0, 0, (int)data.DisplaySize.X, (int)data.DisplaySize.Y);
        ctx->RSSetScissorRects(1, &rect);
        ctx->IASetInputLayout(null);
        ctx->VSSetShader(this.blurFullscreenVertexShader, null, 0);
        ctx->PSSetShader(this.makeStraightShader, null, 0);
        ctx->PSSetShaderResources(0, 1, &source);
        ctx->Draw(3, 0);
    }

    private struct CallbackLayer : IDisposable
    {
        public int Range;
        public ComPtr<ID3D11RenderTargetView> Target;
        public ComPtr<ID3D11ShaderResourceView> Source;
        private Vector2 size;

        public bool TryEnsure(ID3D11Device* device, Vector2 displaySize)
        {
            if (this.size == displaySize)
                return true;

            this.Dispose();
            var desc = new D3D11_TEXTURE2D_DESC
            {
                Width = (uint)displaySize.X,
                Height = (uint)displaySize.Y,
                MipLevels = 1,
                ArraySize = 1,
                Format = DXGI_FORMAT.DXGI_FORMAT_R8G8B8A8_UNORM,
                SampleDesc = new(1, 0),
                BindFlags = (uint)(D3D11_BIND_FLAG.D3D11_BIND_RENDER_TARGET | D3D11_BIND_FLAG.D3D11_BIND_SHADER_RESOURCE),
            };
            using var texture = default(ComPtr<ID3D11Texture2D>);
            if (device->CreateTexture2D(&desc, null, texture.GetAddressOf()).FAILED)
                return false;

            fixed (ID3D11RenderTargetView** target = &this.Target.GetPinnableReference())
            fixed (ID3D11ShaderResourceView** source = &this.Source.GetPinnableReference())
            {
                if (device->CreateRenderTargetView((ID3D11Resource*)texture.Get(), null, target).FAILED ||
                    device->CreateShaderResourceView((ID3D11Resource*)texture.Get(), null, source).FAILED)
                    return false;
            }

            this.size = displaySize;
            return true;
        }

        public void Dispose()
        {
            this.Target.Reset();
            this.Source.Reset();
            this.size = default;
        }
    }
}
