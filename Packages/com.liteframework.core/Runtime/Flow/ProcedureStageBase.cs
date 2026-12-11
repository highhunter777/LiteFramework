// Responsibility: Runs asynchronous stage work with a cancellation token tied to its lifetime.
using System;
using System.Threading;
using System.Threading.Tasks;

using LiteFramework.Core.Logging;


namespace LiteFramework.Core.Flow
{
    /// <summary>
    /// 流程阶段基类：**进流程即建 CTS 并跑 `RunAsync`、离场即 Cancel + Dispose** （子类只写 `RunAsync`，避免漏掉取消语义）。
    /// </summary>
    public abstract class ProcedureStageBase<TId, TReq> : IStage<TId, TReq>
        where TId : struct
    {
        private readonly CancellationToken _rootToken;      // 宿主根令牌（default = 无根——纯 L1/工具场景）
        private CancellationTokenSource _cts;

        /// <param name="rootToken">宿主根取消令牌；传 default 保持无根语义。</param>
        protected ProcedureStageBase(CancellationToken rootToken = default)
        {
            _rootToken = rootToken;
        }

        /// <summary>
        /// 宿主根取消令牌（子类只读口）。
        /// </summary>
        protected CancellationToken RootToken => _rootToken;

        public virtual void OnInit(IStageHost<TId, TReq> m) { }

        public void OnEnter(IStageHost<TId, TReq> m, in TReq req)
        {
            // 链接根令牌：离场取消（本阶段 CTS）与宿主关闭（根）共用一条取消链；无根时退化为独立 CTS。
            _cts = _rootToken == default
                ? new CancellationTokenSource()
                : CancellationTokenSource.CreateLinkedTokenSource(_rootToken);
            _ = ObserveAsync(m, req, _cts.Token);
        }

        public void OnLeave(IStageHost<TId, TReq> m)
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
        }

        public virtual void OnUpdate(IStageHost<TId, TReq> m, float elapseSeconds) { }

        protected abstract Task RunAsync(IStageHost<TId, TReq> m, TReq req, CancellationToken ct);

        private async Task ObserveAsync(IStageHost<TId, TReq> host, TReq request, CancellationToken ct)
        {
            try { await RunAsync(host, request, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception exception) { Fail(host, exception, GetType().Name); }
        }

        /// <summary>
        /// 失败落点：记 Fatal（日志可见）。**不切流程**——错误流转由业务在 catch 里自行
        /// `m.Request(FlowStageId.Error, new ProcedureArgs(ex))`（Core 不引用业务类型）。
        /// </summary>
        protected void Fail(IStageHost<TId, TReq> m, Exception ex, string where)
        {
            Log.For("Procedure").Fatal(where, ex);
        }
    }
}
