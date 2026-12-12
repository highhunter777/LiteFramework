using System;
using LiteFramework.Core.Clock;
using LiteFramework.Gameplay.Gas.Core;
using UnityEngine;

namespace LiteFramework.Gameplay.Gas.Unity
{
    /// <summary>持有角色玩法核心，并将 Unity 固定更新转换为显式模拟步长。</summary>
    [DisallowMultipleComponent]
    public sealed class AbilitySystemHost : MonoBehaviour
    {
        private AbilitySystemCore _core;
        private FixedStepClock _clock;
        private Action<float> _tick;
        private bool _destroyed;

        public AbilitySystemCore Core
        {
            get
            {
                if (_destroyed) throw new ObjectDisposedException(nameof(AbilitySystemHost));
                return _core ?? throw new InvalidOperationException("玩法宿主尚未初始化。");
            }
        }

        public void Initialize(GameplayTagRegistry registry, AttributeSet attributes = null, int actorId = 0,
            FixedStepClock clock = null)
        {
            if (_destroyed) throw new ObjectDisposedException(nameof(AbilitySystemHost));
            if (_core != null) throw new InvalidOperationException("玩法宿主只能初始化一次。");

            _core = new AbilitySystemCore(registry, attributes, actorId);
            _clock = clock;
            _tick = _core.Tick;
        }

        public GasDebugSnapshot CaptureSnapshot() => new GasDebugSnapshot(Core);

        private void FixedUpdate()
        {
            if (_tick == null) return;
            float delta = Time.fixedDeltaTime;
            if (_clock == null) _tick(delta);
            else _clock.Advance(delta, _tick);
        }

        private void OnDestroy()
        {
            _destroyed = true;
            try { _core?.Dispose(); }
            finally
            {
                _core = null;
                _clock = null;
                _tick = null;
            }
        }
    }
}
