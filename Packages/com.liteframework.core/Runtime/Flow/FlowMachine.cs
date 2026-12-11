using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Core.Flow
{
    /// <summary>
    /// 管理应用流程的进入、退出和转换。
    /// </summary>
    public sealed class FlowMachine<TId>
    {
        private readonly Dictionary<TId, IFlow<TId>> _flows = new();
        private IFlow<TId> _current;
        private bool _transitioning;

        public FlowMachine(IEnumerable<IFlow<TId>> flows)
        {
            if (flows == null) throw new ArgumentNullException(nameof(flows));
            foreach (var flow in flows)
            {
                if (flow == null) throw new ArgumentException("Flows cannot contain null.", nameof(flows));
                _flows.Add(flow.Id, flow);
            }
        }

        public bool HasCurrentFlow => _current != null;
        public TId CurrentId => (_current ?? throw new InvalidOperationException("No flow is active.")).Id;

        public async ValueTask TransitionAsync(TId targetId, CancellationToken ct = default)
        {
            EnsureIdle();
            ct.ThrowIfCancellationRequested();
            if (!_flows.TryGetValue(targetId, out var target))
                throw new ArgumentException($"Unknown flow '{targetId}'.", nameof(targetId));
            if (ReferenceEquals(target, _current)) return;

            _transitioning = true;
            try
            {
                await ExitCurrentAsync(ct);
                ct.ThrowIfCancellationRequested();
                await target.OnEnterAsync(ct);
                _current = target;
            }
            finally { _transitioning = false; }
        }

        public async ValueTask StopAsync(CancellationToken ct = default)
        {
            EnsureIdle();
            ct.ThrowIfCancellationRequested();
            _transitioning = true;
            try { await ExitCurrentAsync(ct); }
            finally { _transitioning = false; }
        }

        private async ValueTask ExitCurrentAsync(CancellationToken ct)
        {
            if (_current == null) return;
            await _current.OnExitAsync(ct);
            _current = null;
        }

        private void EnsureIdle()
        {
            if (_transitioning) throw new InvalidOperationException("A flow transition is already in progress.");
        }
    }
}
