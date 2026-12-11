using System;
using System.Threading;
using System.Threading.Tasks;
using DG.Tweening;

namespace LiteFramework.Tween.Dotween
{
    /// <summary>将 DOTween 的完成、终止和取消事件转换为可等待操作。</summary>
    public static class DotweenAwaitExtensions
    {
        /// <summary>从驱动 Tween 的线程开始等待，取消时在调用方的同步上下文中终止 Tween。</summary>
        public static async ValueTask AwaitAsync(this DG.Tweening.Tween tween, CancellationToken ct = default,
            bool completeOnCancel = false)
        {
            if (tween == null) throw new ArgumentNullException(nameof(tween));
            if (!tween.IsActive() || tween.IsComplete())
            {
                ct.ThrowIfCancellationRequested();
                return;
            }

            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            bool terminated = false;
            tween.onComplete += OnCompleted;
            tween.onKill += OnKilled;
            using CancellationTokenRegistration registration = ct.Register(
                state => ((TaskCompletionSource<bool>)state).TrySetResult(false), completion, false);

            try
            {
                if (await completion.Task) return;
                bool shouldKill = !terminated && tween.IsActive();
                Detach();
                if (shouldKill) tween.Kill(completeOnCancel);
                ct.ThrowIfCancellationRequested();
                throw new OperationCanceledException("Tween 在完成前终止。");
            }
            finally { Detach(); }

            void OnCompleted()
            {
                Detach();
                completion.TrySetResult(true);
            }

            void OnKilled()
            {
                Detach();
                completion.TrySetResult(false);
            }

            void Detach()
            {
                if (terminated) return;
                terminated = true;
                tween.onComplete -= OnCompleted;
                tween.onKill -= OnKilled;
            }
        }
    }
}
