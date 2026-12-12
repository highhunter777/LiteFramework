using System;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Errors;
using YooAsset;

namespace LiteFramework.Asset.YooAsset
{
    /// <summary>将 YooAsset 完成事件桥接为支持等待取消的标准任务。</summary>
    internal static class YooAssetOperationExtensions
    {
        internal static readonly ErrorCode OperationFailed = new ErrorCode("yooasset.operation-failed");

        public static Task AsTask(this AsyncOperationBase operation, CancellationToken ct) =>
            Observe<AsyncOperationBase>(cb => operation.Completed += cb, cb => operation.Completed -= cb, ct);

        public static Task AsTask(this AssetHandle handle, CancellationToken ct) =>
            Observe<AssetHandle>(cb => handle.Completed += cb, cb => { if (handle.IsValid) handle.Completed -= cb; }, ct);

        public static Task AsTask(this SceneHandle handle, CancellationToken ct) =>
            Observe<SceneHandle>(cb => handle.Completed += cb, cb => { if (handle.IsValid) handle.Completed -= cb; }, ct);

        internal static async Task Observe<T>(Action<Action<T>> subscribe, Action<Action<T>> unsubscribe, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnCompleted(T _) => completion.TrySetResult(true);

            using (ct.Register(() => completion.TrySetCanceled(ct)))
            {
                subscribe(OnCompleted);
                try { await completion.Task; }
                finally { unsubscribe(OnCompleted); }
            }
        }

        internal static void RequireSuccess(this AsyncOperationBase operation, string action)
        {
            if (operation.Status != EOperationStatus.Succeeded)
                throw new LiteException(OperationFailed, action + "：" + operation.Error,
                    kind: ErrorKind.Unavailable);
        }
    }
}
