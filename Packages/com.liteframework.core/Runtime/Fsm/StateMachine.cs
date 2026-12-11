// Responsibility: Provides hierarchical state machine behavior for the LiteFramework core.
using System;
using System.Collections.Generic;

namespace LiteFramework.Core.Fsm
{
    public sealed class StateMachine<TContext> where TContext : class
    {
        private enum Phase : byte { Unstarted, Idle, Ticking, Exiting, Entering }
        private enum TransitionMode : byte { Normal, Complete, Force }

        private readonly TContext _context;
        private readonly Dictionary<StateId, IState<TContext>> _states;

        private IState<TContext> _current;
        private Phase _phase;
        private IState<TContext> _pendingTarget;
        private TransitionMode _pendingMode;
        private int _transitionCount;

        public IState<TContext> CurrentState => _current;
        public StateId CurrentStateId => _current.Id;
        public bool IsStarted => _phase != Phase.Unstarted;
        public int MaxTransitionsPerTick { get; }

        public StateMachine(TContext context, int maxTransitionsPerTick = 8, int initialCapacity = 8)
        {
            _context = context;
            MaxTransitionsPerTick = maxTransitionsPerTick;
            _states = new Dictionary<StateId, IState<TContext>>(initialCapacity);
        }

        // ================= 1. 注册与启动 =================

        public void RegisterState(IState<TContext> state)
            => _states.Add(state.Id, state);

        public void Start(StateId initialStateId)
        {
            _current = _states[initialStateId];
            _phase = Phase.Entering;
            _current.OnEnter(_context);
            DrainPending();
            _phase = Phase.Idle;
        }

        // ================= 2. 状态切换 =================

        public bool RequestTransition(StateId targetId)
            => TryTransition(targetId, TransitionMode.Normal);

        public bool CompleteTo(StateId targetId)
            => TryTransition(targetId, TransitionMode.Complete);

        public bool ForceTransition(StateId targetId)
            => TryTransition(targetId, TransitionMode.Force);

        public void Tick(float fixedDt)
        {
            _phase = Phase.Ticking;
            _transitionCount = 0;
            _current.OnTick(_context, fixedDt);
            _phase = Phase.Idle;
        }

        // ================= 3. 调度与守卫 =================

        private bool TryTransition(StateId targetId, TransitionMode mode)
        {
            var target = _states[targetId];

            // 换场期间重入：不递归，进挂起槽按优先级抢座
            if (_phase == Phase.Exiting || _phase == Phase.Entering)
            {
                if (_phase == Phase.Entering && !CanTransition(target, mode))
                    return false;
                if (_pendingTarget != null && !ShouldReplacePending(target, mode))
                    return false;

                _pendingTarget = target;
                _pendingMode = mode;
                return true;
            }

            if (!CanTransition(target, mode)) return false;

            Phase returnPhase = _phase;
            if (returnPhase != Phase.Ticking) _transitionCount = 0;

            ExecuteTransition(target);
            DrainPending();

            _phase = returnPhase;
            return true;
        }

        private void ExecuteTransition(IState<TContext> target)
        {
            if (++_transitionCount > MaxTransitionsPerTick)
                throw new InvalidOperationException($"Exceeded max transitions ({MaxTransitionsPerTick}).");

            var prev = _current;
            _phase = Phase.Exiting;
            prev.OnExit(_context);

            _current = target;
            _phase = Phase.Entering;
            target.OnEnter(_context);
        }

        private void DrainPending()
        {
            while (_pendingTarget != null)
            {
                var next = _pendingTarget;
                var mode = _pendingMode;
                _pendingTarget = null;
                _pendingMode = TransitionMode.Normal;

                if (CanTransition(next, mode))
                    ExecuteTransition(next);
            }
        }

        private bool CanTransition(IState<TContext> target, TransitionMode mode)
        {
            if (_current.Id == target.Id || _current.IsTerminal) return false;

            switch (mode)
            {
                case TransitionMode.Normal:
                    if (target.Priority < _current.Priority || !_current.CanExit(_context))
                        return false;
                    break;
                case TransitionMode.Complete:
                    if (!_current.CanExit(_context))
                        return false;
                    break;
                case TransitionMode.Force:
                    break;
            }

            return target.CanEnter(_context);
        }

        private bool ShouldReplacePending(IState<TContext> candidate, TransitionMode mode)
        {
            if (_pendingMode == TransitionMode.Force && mode != TransitionMode.Force) return false;
            if (mode != TransitionMode.Force && candidate.Priority < _pendingTarget.Priority) return false;
            return true;
        }
    }
}