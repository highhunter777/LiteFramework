using System;
using System.Collections.Generic;
using LiteFramework.Core.Clock;

namespace LiteFramework.Core.Fsm
{
    /// <summary>
    /// 运行嵌套同步状态并按叶到根顺序传递事件。
    /// </summary>
    public sealed class HierarchicalStateMachine<TContext> : ISimulationTickable where TContext : class
    {
        /// <summary>
        /// 标识层级状态机当前的执行阶段。
        /// </summary>
        private enum Phase : byte { Unstarted, Idle, Ticking, Exiting, Entering }

        /// <summary>
        /// 保存状态及其在层级中的父节点关系。
        /// </summary>
        private sealed class Node
        {
            public readonly IState<TContext> State;
            public readonly StateId? ParentId;
            public readonly StateId? DefaultChildId;

            public Node Parent;
            public Node DefaultChild;
            public Node[] Path;

            public Node(IState<TContext> state, StateId? parentId, StateId? defaultChildId)
            {
                State = state;
                ParentId = parentId;
                DefaultChildId = defaultChildId;
            }
        }

        private readonly TContext _context;
        private readonly Dictionary<StateId, Node> _nodes;
        private readonly Node[] _activePath;

        private int _activeDepth;
        private Phase _phase;
        private Node _pendingTarget;
        private bool _pendingForce;
        private int _transitionCount;
        private int _version;

        private Node CurrentLeafNode => _activeDepth > 0 ? _activePath[_activeDepth - 1] : null;

        public IState<TContext> CurrentLeaf => (CurrentLeafNode ?? throw new InvalidOperationException("No state is active.")).State;
        public StateId CurrentLeafId => CurrentLeaf.Id;
        public bool IsStarted => _phase != Phase.Unstarted;
        public int MaxTransitionsPerTick { get; }
        public int MaxDepth { get; }

        public HierarchicalStateMachine(
            TContext context,
            int maxTransitionsPerTick = 8,
            int maxDepth = 16,
            int initialCapacity = 16)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            if (maxDepth <= 0) throw new ArgumentOutOfRangeException(nameof(maxDepth));
            if (maxTransitionsPerTick <= 0) throw new ArgumentOutOfRangeException(nameof(maxTransitionsPerTick));
            MaxTransitionsPerTick = maxTransitionsPerTick;
            MaxDepth = maxDepth;
            _nodes = new Dictionary<StateId, Node>(initialCapacity);
            _activePath = new Node[maxDepth];
        }


        public void RegisterState(
            IState<TContext> state,
            StateId? parentId = null,
            StateId? defaultChildId = null)
        {
            if (IsStarted) throw new InvalidOperationException("State registration is closed.");
            if (state == null) throw new ArgumentNullException(nameof(state));
            _nodes.Add(state.Id, new Node(state, parentId, defaultChildId));
        }

        public void Start(StateId initialStateId)
        {
            if (IsStarted) throw new InvalidOperationException("The state machine has already started.");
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
                if (node.ParentId.HasValue && !_nodes.TryGetValue(node.ParentId.Value, out node.Parent))
                    throw new InvalidOperationException($"No parent is registered for state {node.State.Id}.");
                if (node.DefaultChildId.HasValue && !_nodes.TryGetValue(node.DefaultChildId.Value, out node.DefaultChild))
                    throw new InvalidOperationException($"No default child is registered for state {node.State.Id}.");
            }

            var ancestors = new HashSet<Node>();
            foreach (var node in _nodes.Values)
            {
                if (node.DefaultChild != null && !ReferenceEquals(node.DefaultChild.Parent, node))
                    throw new InvalidOperationException($"The default child of {node.State.Id} must be a direct child.");

                ancestors.Clear();
                for (var ancestor = node; ancestor != null; ancestor = ancestor.Parent)
                {
                    if (!ancestors.Add(ancestor))
                        throw new InvalidOperationException($"The parent chain for {node.State.Id} contains a cycle.");
                }

                int depth = ancestors.Count;
                if (depth > MaxDepth)
                    throw new InvalidOperationException($"State {node.State.Id} exceeds the maximum depth of {MaxDepth}.");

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


        public bool RequestTransition(StateId targetId, bool force = false)
        {
            EnsureStarted();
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


        public void Tick(float fixedDt)
        {
            EnsureStarted();
            if (_phase != Phase.Idle) throw new InvalidOperationException("Tick is already in progress or a state is changing.");
            _phase = Phase.Ticking;
            _transitionCount = 0;

            try
            {
                int version = _version;
                for (int i = 0; i < _activeDepth; i++)
                {
                    _activePath[i].State.OnTick(_context, fixedDt);
                    if (_version != version) break;
                }
            }
            finally { _phase = Phase.Idle; }
        }

        public bool DispatchEvent<TEvent>(in TEvent evt) where TEvent : struct
        {
            EnsureStarted();
            int version = _version;
            for (int i = _activeDepth - 1; i >= 0; i--)
            {
                if (_activePath[i].State is IStateEventHandler<TContext, TEvent> handler &&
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
            EnsureStarted();
            for (int i = 0; i < _activeDepth; i++)
                if (_activePath[i].State.Id == stateId) return true;
            return false;
        }


        private bool CanTransition(Node targetLeaf, bool force)
        {
            if (ReferenceEquals(CurrentLeafNode, targetLeaf)) return false;

            Node[] targetPath = targetLeaf.Path;
            int lca = FindLcaDepth(targetPath);

            for (int i = _activeDepth - 1; i >= lca; i--)
                if (_activePath[i].State.IsTerminal) return false;

            if (!force)
            {
                if (CurrentLeafNode != null && targetLeaf.State.Priority < CurrentLeafNode.State.Priority) return false;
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

        private void EnsureStarted()
        {
            if (!IsStarted) throw new InvalidOperationException("Start the state machine before driving it.");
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
