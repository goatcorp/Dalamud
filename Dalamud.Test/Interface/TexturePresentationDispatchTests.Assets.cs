using System;
using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

using Dalamud.Interface.Internal;
using Dalamud.Interface.Textures.Internal;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.IoC.Internal;
using Dalamud.Storage.Assets;
using Dalamud.Utility;

using Xunit;

namespace Dalamud.Test.Interface;

public partial class TexturePresentationDispatchTests
{
    [Fact]
    public Task ColdBuiltInTexturesCanLoadDuringDrawWhileConversionWaitsForPresent() =>
        Task.Factory.StartNew(
            () => CheckColdAssetLookup(TestContext.Current.CancellationToken),
            TestContext.Current.CancellationToken,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

    // The simulated Draw must retain framework ownership on the same thread across both waits.
    private static void CheckColdAssetLookup(CancellationToken cancellationToken)
    {
        const BindingFlags instance = BindingFlags.NonPublic | BindingFlags.Instance;
        using var fixture = new DispatchFixture();
        using var device = new ResourceCreationFixture(fixture.Textures);
        using var cleanup = new DisposeSafety.ScopedFinalizer();
        if (CoInitializeEx(0, 0) >= 0)
            cleanup.Add(CoUninitialize);
        var wic = cleanup.Add(new TextureManager.WicManager(fixture.Textures));
        var manager = (InterfaceManager)typeof(TextureManager).GetField("interfaceManager", instance)!.GetValue(fixture.Textures)!;
        var retirements = new ConcurrentQueue<Action>();
        SetField(manager, "pendingRetireQueue", retirements);
        SetField(fixture.Textures, "wicManager", wic);
        SetField(fixture.Textures, "assetCreationLock", new Lock());
        Provide(new ServiceContainer());
        Provide(fixture.Textures);
        Provide(manager);
        cleanup.Add(() =>
        {
            while (retirements.TryDequeue(out var action))
                action();
        });

        // Supply a one-pixel PNG locally. Empty4X4 uses the embedded raw bytes.
        var path = Path.GetTempFileName();
        cleanup.Add(() => File.Delete(path));
        File.WriteAllBytes(path, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
        using var logo = File.OpenRead(path);
        using var finalizer = new DisposeSafety.ScopedFinalizer();
        var assets = (DalamudAssetManager)RuntimeHelpers.GetUninitializedObject(typeof(DalamudAssetManager));
        var files = new Task<FileStream>[(int)DalamudAsset.Logo + 1];
        files[(int)DalamudAsset.Logo] = Task.FromResult(logo);
        SetField(assets, "fileStreams", files);
        SetField(assets, "textureWraps", new Task<IDalamudTextureWrap>[files.Length]);
        SetField(assets, "scopedFinalizer", finalizer);

        using var loader = new DynamicPriorityQueueLoader(1);
        SetField(fixture.Textures, "dynamicPriorityTextureLoader", loader);
        var conversion = loader.LoadAsync(null, ct => fixture.Run(() => 42).WaitAsync(ct), cancellationToken);
        Assert.True(SpinWait.SpinUntil(() => !fixture.BeforeRender.IsEmpty, WorkerTimeout));
        try
        {
            using var draw = ThreadSafety.NativeFrameworkRenderSyncRoot.EnterScope();
            var png = assets.GetDalamudTextureWrapAsync(DalamudAsset.Logo).WaitAsync(WorkerTimeout, cancellationToken).GetAwaiter().GetResult();
            var raw = assets.GetDalamudTextureWrapAsync(DalamudAsset.Empty4X4).WaitAsync(WorkerTimeout, cancellationToken).GetAwaiter().GetResult();
            Assert.Equal(1, png.Width);
            Assert.Equal(4, raw.Width);
            Assert.Same(png, assets.GetDalamudTextureWrap(DalamudAsset.Logo));
            Assert.False(conversion.IsCompleted);
        }
        finally
        {
            using (fixture.RenderLock.EnterScope())
                fixture.DrainBeforeRender();
        }

        Assert.Equal(42, conversion.WaitAsync(WorkerTimeout, cancellationToken).GetAwaiter().GetResult());
        Assert.Empty(fixture.BeforeRender);

        static void SetField<T>(object target, string name, T value) =>
            target.GetType().GetField(name, instance)!.SetValue(target, value);

        void Provide<T>(T service) where T : IServiceType
        {
            var field = typeof(Service<T>).GetField("instanceTcs", BindingFlags.Static | BindingFlags.NonPublic)!;
            var previous = field.GetValue(null);
            var source = new TaskCompletionSource<T>();
            source.SetResult(service);
            field.SetValue(null, source);
            cleanup.Add(() => field.SetValue(null, previous));
        }
    }

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(nint reserved, uint flags);

    [DllImport("ole32.dll")]
    private static extern void CoUninitialize();
}
