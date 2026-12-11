using System;
using System.Collections.Generic;
using LiteFramework.Core.Clock;

namespace LiteFramework.Core.Fsm
{
    /// <summary>
    /// 运行带守卫条件和转换次数限制的同步状态机。
    /// </summary>
    public sealed class StateMachine<TContext> : ISimulationTickable where TContext : class
    {
        /// <summary>
        /// 标识状态机当前的执行阶段。
        /// </summary>
        private enum Phase : byte { Unstarted, Idle, Ticking, Exiting, Entering }
        /// <summary>
        /// 区分普通、完成与强制状态切换。
        /// </summary>
        private enum TransitionMode : byte { Normal, Complete, Force }

        private readonly TContext _context;
        private readonly Dictionary<StateId, IState<TContext>> _states;

        private IState<TContext> _current;
        private Phase _phase;
        private IState<TContext> _pendingTarget;
        private TransitionMode _pendingMode;
        private int _transitionCount;

        public IState<TContext> CurrentState => _current ?? throw new InvalidOperationException("No state is active.");
        public StateId CurrentStateId => CurrentState.Id;
        public bool IsStarted => _phase != Phase.Unstarted;
        public int MaxTransitionsPerTick { get; }

        public StateMachine(TContext context, int maxTransitionsPerTick = 8, int initialCapacity = 8)
        {
            _context = context ?? throw new ArgumentNullException(nameof(context));
            if (maxTransitionsPerTick <= 0) throw new ArgumentOutOfRangeException(nameof(maxTransitionsPerTick));
            MaxTransitionsPerTick = maxTransitionsPerTick;
            _states = new Dictionary<StateId, IState<TContext>>(initialCapacity);
        }


        public void RegisterState(IState<TContext> state)
        {
            if (IsStarted) throw new InvalidOperationException("State registration is closed.");
            if (state == null) throw new ArgumentNullException(nameof(state));
            _states.Add(state.Id, state);
        }

        public void Start(StateId initialStateId)
        {
            if (IsStarted) throw new InvalidOperationException("The state machine has already started.");
            _current = _states[initialStateId];
            _phase = Phase.Entering;
            _current.OnEnter(_context);
            DrainPending();
            _phase = Phase.Idle;
        }


        public bool RequestTransition(StateId targetId)
            => TryTransition(targetId, TransitionMode.Normal);

        public bool CompleteTo(StateId targetId)
            => TryTransition(targetId, TransitionMode.Complete);

        public bool ForceTransition(StateId targetId)
            => TryTransition(targetId, TransitionMode.Force);

        public void Tick(float fixedDt)
        {
            var current = CurrentState;
            if (_phase != Phase.Idle) throw new InvalidOperationException("Tick is already in progress or a state is changing.");
            _phase = Phase.Ticking;
            _transitionCount = 0;
            try { current.OnTick(_context, fixedDt); }
            finally { _phase = Phase.Idle; }
        }


        private bool TryTransition(StateId targetId, TransitionMode mode)
        {
            if (!IsStarted) throw new InvalidOperationException("Start the state machine before driving it.");
            var target = _states[targetId];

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
