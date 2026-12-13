using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Boot;
using UnityEngine;

namespace LiteFramework.Async.UniTask
{
    /// <summary>在标准异步类型与 UniTask 之间转换并连接 Unity 对象生命周期。</summary>
    public static class UniTaskBridgeExtensions
    {
        public static Cysharp.Threading.Tasks.UniTask AsUniTask(this Task task) => Cysharp.Threading.Tasks.UniTaskExtensions.AsUniTask(task, false);
        public static Cysharp.Threading.Tasks.UniTask<T> AsUniTask<T>(this Task<T> task) => Cysharp.Threading.Tasks.UniTaskExtensions.AsUniTask(task, false);
        public static Cysharp.Threading.Tasks.UniTask AsUniTask(this ValueTask task) => Cysharp.Threading.Tasks.UniTaskValueTaskExtensions.AsUniTask(task);
        public static Cysharp.Threading.Tasks.UniTask<T> AsUniTask<T>(this ValueTask<T> task) => Cysharp.Threading.Tasks.UniTaskValueTaskExtensions.AsUniTask(task);
        public static Task AsTask(this Cysharp.Threading.Tasks.UniTask task) => task.AsTask();
        public static Task<T> AsTask<T>(this Cysharp.Threading.Tasks.UniTask<T> task) => task.AsTask();
        public static Cysharp.Threading.Tasks.UniTask RunUniTaskAsync(this BootPipeline pipeline, System.IProgress<float> progress = null,
            CancellationToken ct = default) =>
            (pipeline ?? throw new System.ArgumentNullException(nameof(pipeline))).RunAsync(progress, ct).AsUniTask();

        public static CancellationTokenSource LinkToDestroy(this GameObject gameObject, CancellationToken token = default)
        {
            if (gameObject == null) throw new System.ArgumentNullException(nameof(gameObject));
            return CancellationTokenSource.CreateLinkedTokenSource(token, gameObject.GetCancellationTokenOnDestroy());
        }
    }

    /// <summary>提供基于 Unity PlayerLoop 的帧与条件等待。</summary>
    public interface IUnityFrameWaiter
    {
        Cysharp.Threading.Tasks.UniTask NextFrameAsync(PlayerLoopTiming timing = PlayerLoopTiming.Update, CancellationToken ct = default);
        Cysharp.Threading.Tasks.UniTask DelayFramesAsync(int frames, PlayerLoopTiming timing = PlayerLoopTiming.Update, CancellationToken ct = default);
        Cysharp.Threading.Tasks.UniTask DelayAsync(float seconds, PlayerLoopTiming timing = PlayerLoopTiming.Update, CancellationToken ct = default);
        Cysharp.Threading.Tasks.UniTask WaitUntilAsync(System.Func<bool> predicate, PlayerLoopTiming timing = PlayerLoopTiming.Update, CancellationToken ct = default);
    }

    /// <summary>实现可取消的 Unity PlayerLoop 等待。</summary>
    public sealed class UnityFrameWaiter : IUnityFrameWaiter
    {
        public Cysharp.Threading.Tasks.UniTask NextFrameAsync(PlayerLoopTiming timing = PlayerLoopTiming.Update, CancellationToken ct = default) => Cysharp.Threading.Tasks.UniTask.Yield(timing, ct);
        public Cysharp.Threading.Tasks.UniTask DelayFramesAsync(int frames, PlayerLoopTiming timing = PlayerLoopTiming.Update, CancellationToken ct = default)
        { if (frames < 0) throw new System.ArgumentOutOfRangeException(nameof(frames)); return Cysharp.Threading.Tasks.UniTask.DelayFrame(frames, timing, ct); }
        public Cysharp.Threading.Tasks.UniTask DelayAsync(float seconds, PlayerLoopTiming timing = PlayerLoopTiming.Update, CancellationToken ct = default)
        { if (seconds < 0) throw new System.ArgumentOutOfRangeException(nameof(seconds)); return Cysharp.Threading.Tasks.UniTask.Delay(System.TimeSpan.FromSeconds(seconds), ignoreTimeScale: false, delayTiming: timing, cancellationToken: ct); }
        public Cysharp.Threading.Tasks.UniTask WaitUntilAsync(System.Func<bool> predicate, PlayerLoopTiming timing = PlayerLoopTiming.Update, CancellationToken ct = default)
        { if (predicate == null) throw new System.ArgumentNullException(nameof(predicate)); return Cysharp.Threading.Tasks.UniTask.WaitUntil(predicate, timing, ct); }
    }

    /// <summary>为资源服务提供 UniTask 加载便捷方法。</summary>
    public static class AssetServiceUniTaskExtensions
    {
        public static UniTask<AssetLease<T>> LoadUniTaskAsync<T>(this IAssetService assets, AssetKey key, CancellationToken ct = default) where T : class =>
            (assets ?? throw new System.ArgumentNullException(nameof(assets))).LoadAsync<T>(key, ct).AsUniTask();
        public static UniTask<(bool Found, AssetLease<T> Lease)> TryLoadUniTaskAsync<T>(this IAssetService assets, AssetKey key, CancellationToken ct = default) where T : class =>
            (assets ?? throw new System.ArgumentNullException(nameof(assets))).TryLoadAsync<T>(key, ct).AsUniTask();
    }
}
