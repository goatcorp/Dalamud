using System;
using System.Threading;
using System.Threading.Tasks;

using Dalamud.Interface.Textures.TextureWraps.Internal;
using Dalamud.Utility;

using Xunit;

namespace Dalamud.Test.Interface;

public partial class TexturePresentationDispatchTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ViewportCancellationCompletesFirstCaptureWithoutAnotherTick(bool automatic)
    {
        using var cancellation = new CancellationTokenSource();
        var capture = new ViewportTextureWrap(new() { AutoUpdate = automatic }, null, null, cancellation.Token);
        try
        {
            // A resize can leave the first copy pending until a retry tick that cancellation removes.
            var first = capture.FirstUpdateTask;
            Assert.False(first.IsCompleted);
            cancellation.Cancel();
            Assert.True(first.IsCanceled);
            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
            Assert.Equal(cancellation.Token, error.CancellationToken);
        }
        finally
        {
            ((IDeferredDisposable)capture).RealDispose();
            GC.SuppressFinalize(capture);
        }
    }
}
