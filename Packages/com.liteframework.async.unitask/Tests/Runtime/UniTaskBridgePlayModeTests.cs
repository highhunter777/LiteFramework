using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using LiteFramework.Async.UniTask;

namespace LiteFramework.Async.UniTask.Tests
{
    /// <summary>验证 UniTask 转换、帧等待与对象销毁取消。</summary>
    public sealed class UniTaskBridgePlayModeTests
    {
        [UnityTest]
        public IEnumerator TaskAndFrameWaiterComplete() => Cysharp.Threading.Tasks.UniTask.ToCoroutine(async () =>
        {
            Task<int> task = Task.FromResult(9);
            Assert.That(await task.AsUniTask(), Is.EqualTo(9));
            ValueTask<int> valueTask = new ValueTask<int>(12);
            Assert.That(await valueTask.AsUniTask(), Is.EqualTo(12));
            var waiter = new UnityFrameWaiter();
            await waiter.NextFrameAsync();
            await waiter.DelayFramesAsync(1);
            await waiter.WaitUntilAsync(() => true);
            using var cancellation = new CancellationTokenSource();
            Cysharp.Threading.Tasks.UniTask pending = waiter.DelayFramesAsync(100, ct: cancellation.Token);
            cancellation.Cancel();
            try { await pending; Assert.Fail("帧等待应响应取消令牌。"); }
            catch (System.OperationCanceledException) { }
        });

        [UnityTest]
        public IEnumerator DestroyCancellationIsPropagated() => Cysharp.Threading.Tasks.UniTask.ToCoroutine(async () =>
        {
            var gameObject = new GameObject("CancellationTarget");
            CancellationTokenSource linked = gameObject.LinkToDestroy();
            Object.Destroy(gameObject);
            await Cysharp.Threading.Tasks.UniTask.Yield();
            Assert.That(linked.IsCancellationRequested, Is.True);
            linked.Dispose();
        });
    }
}
