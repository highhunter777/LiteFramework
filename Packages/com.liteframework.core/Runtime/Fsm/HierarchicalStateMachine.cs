// Responsibility: Provides hierarchical state machine behavior for the LiteFramework core.
using System;
using System.Collections.Generic;
using LiteFramework.Core.Simulation;

namespace LiteFramework.Core.Fsm
{
    public sealed class HierarchicalStateMachine<TContext> : ISimulationTickable where TContext : class
    {
        private enum Phase : byte { Unstarted, Idle, Ticking, Exiting, Entering }

        private sealed class Node
        {
            public readonly IHState<TContext> State;
            public readonly StateId? ParentId;
            public readonly StateId? DefaultChildId;

            public Node Parent;
            public Node DefaultChild;
            public Node[] Path; // BuildTree 时预存 [Root .. this]，运行期 0 B GC

            public Node(IHState<TContext> state, StateId? parentId, StateId? defaultChildId)
            {
                State = state;
                ParentId = parentId;
                DefaultChildId = defaultChildId;
            }
        }

        private readonly TContext _context;
        private readonly Dictionary<StateId, Node> _nodes;
        private readonly Node[] _activePath; // 当前活跃链 [Root .. CurrentLeaf]

        private int _activeDepth;
        private Phase _phase;
        private Node _pendingTarget;
        private bool _pendingForce;
        private int _transitionCount;
        private int _version; // 切状态就 +1，用于中断旧的 Tick / 事件冒泡

        private Node CurrentLeafNode => _activeDepth > 0 ? _activePath[_activeDepth - 1] : null;

        public IHState<TContext> CurrentLeaf => CurrentLeafNode?.State;
        public StateId CurrentLeafId => CurrentLeafNode.State.Id;
        public bool IsStarted => _phase != Phase.Unstarted;
        public int MaxTransitionsPerTick { get; }
        public int MaxDepth { get; }

        public HierarchicalStateMachine(
            TContext context,
            int maxTransitionsPerTick = 8,
            int maxDepth = 16,
            int initialCapacity = 16)
        {
            _context = context;
            MaxTransitionsPerTick = maxTransitionsPerTick;
            MaxDepth = maxDepth;
            _nodes = new Dictionary<StateId, Node>(initialCapacity);
            _activePath = new Node[maxDepth];
        }

        // ================= 1. 注册与启动 =================

        public void RegisterState(
            IHState<TContext> state,
            StateId? parentId = null,
            StateId? defaultChildId = null)
        {
            _nodes.Add(state.Id, new Node(state, parentId, defaultChildId));
        }

        public void Start(StateId initialStateId)
        {
            BuildTree();

            Node leaf = ResolveToLeaf(_nodes[initialStateId]);
            EnterFrom(0, leaf.Path);
            DrainPending();
            _phase = Phase.Idle;
        }

        private void BuildTree()
        {
            foreach (var node in _nodes.Values)
            {
                if (node.ParentId.HasValue) node.Parent = _nodes[node.ParentId.Value];
                if (node.DefaultChildId.HasValue) node.DefaultChild = _nodes[node.DefaultChildId.Value];
            }

            foreach (var node in _nodes.Values)
            {
                int depth = 0;
                for (var cur = node; cur != null; cur = cur.Parent) depth++;

                var path = new Node[depth];
                var p = node;
                for (int i = depth - 1; i >= 0; i--)
                {
                    path[i] = p;
                    p = p.Parent;
                }
                node.Path = path;
            }
        }

        // ================= 2. 状态切换（核心） =================

        public bool RequestTransition(StateId targetId, bool force = false)
        {
            Node targetLeaf = ResolveToLeaf(_nodes[targetId]);

            if (_phase == Phase.Exiting || _phase == Phase.Entering)
            {
                if (_phase == Phase.Entering && !CanTransition(targetLeaf, force))
                    return false;
                if (_pendingTarget != null && !ShouldReplacePending(targetLeaf, force))
                    return false;

                _pendingTarget = targetLeaf;
                _pendingForce = force;
                return true;
            }

            if (!CanTransition(targetLeaf, force)) return false;

            Phase returnPhase = _phase;
            if (returnPhase != Phase.Ticking) _transitionCount = 0;

            ExecuteTransition(targetLeaf);
            DrainPending();

            _phase = returnPhase;
            return true;
        }

        private void ExecuteTransition(Node targetLeaf)
        {
            if (++_transitionCount > MaxTransitionsPerTick)
                throw new InvalidOperationException($"Exceeded max transitions ({MaxTransitionsPerTick}).");

            int lca = FindLcaDepth(targetLeaf.Path);
            _version++;
            ExitTo(lca);
            EnterFrom(lca, targetLeaf.Path);
        }

        private void DrainPending()
        {
            while (_pendingTarget != null)
            {
                var next = _pendingTarget;
                var force = _pendingForce;
                _pendingTarget = null;
                _pendingForce = false;

                if (CanTransition(next, force))
                    ExecuteTransition(next);
            }
        }

        // ================= 3. 运行驱动 =================

        public void Tick(float fixedDt)
        {
            _phase = Phase.Ticking;
            _transitionCount = 0;

            int version = _version;
            for (int i = 0; i < _activeDepth; i++)
            {
                _activePath[i].State.OnTick(_context, fixedDt);
                if (_version != version) break;
            }

            _phase = Phase.Idle;
        }

        public bool DispatchEvent<TEvent>(in TEvent evt) where TEvent : struct
        {
            int version = _version;
            for (int i = _activeDepth - 1; i >= 0; i--)
            {
                if (_activePath[i].State is IHStateEventHandler<TContext, TEvent> handler &&
                    handler.OnEvent(_context, in evt))
                {
                    return true;
                }
                if (_version != version) return false;
            }
            return false;
        }

        public bool IsInState(StateId stateId)
        {
            for (int i = 0; i < _activeDepth; i++)
                if (_activePath[i].State.Id == stateId) return true;
            return false;
        }

        // ================= 4. LCA 与守卫 =================

        private bool CanTransition(Node targetLeaf, bool force)
        {
            if (ReferenceEquals(CurrentLeafNode, targetLeaf)) return false;

            Node[] targetPath = targetLeaf.Path;
            int lca = FindLcaDepth(targetPath);

            for (int i = _activeDepth - 1; i >= lca; i--)
                if (_activePath[i].State.IsTerminal) return false;

            if (!force)
            {
                if (targetLeaf.State.Priority < CurrentLeafNode.State.Priority) return false;
                for (int i = _activeDepth - 1; i >= lca; i--)
                    if (!_activePath[i].State.CanExit(_context)) return false;
            }

            for (int i = lca; i < targetPath.Length; i++)
                if (!targetPath[i].State.CanEnter(_context)) return false;

            return true;
        }

        private void ExitTo(int lca)
        {
            _phase = Phase.Exiting;
            for (int i = _activeDepth - 1; i >= lca; i--)
            {
                _activePath[i].State.OnExit(_context);
                _activePath[i] = null;
                _activeDepth = i;
            }
        }

        private void EnterFrom(int lca, Node[] targetPath)
        {
            _phase = Phase.Entering;
            for (int i = lca; i < targetPath.Length; i++)
            {
                var node = targetPath[i];
                _activePath[i] = node;
                _activeDepth = i + 1;
                node.State.OnEnter(_context);
            }
        }

        private bool ShouldReplacePending(Node candidate, bool force)
        {
            if (_pendingForce && !force) return false;
            if (!force && candidate.State.Priority < _pendingTarget.State.Priority) return false;
            return true;
        }

        private static Node ResolveToLeaf(Node node)
        {
            while (node.DefaultChild != null) node = node.DefaultChild;
            return node;
        }

        private int FindLcaDepth(Node[] targetPath)
        {
            int min = _activeDepth < targetPath.Length ? _activeDepth : targetPath.Length;
            int lca = 0;
            while (lca < min && ReferenceEquals(_activePath[lca], targetPath[lca]))
                lca++;
            return lca;
        }
    }
}