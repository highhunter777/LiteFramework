using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using LiteFramework.Core.Utils;

namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>按显式步长驱动单个角色的标签、属性、效果、技能和表现提示。</summary>
    public sealed partial class AbilitySystemCore : IDisposable
    {
        private readonly GameplayTagCountContainer _tags;
        private readonly AttributeSet _attributes;
        private readonly Queue<GameplayCueEvent> _pendingCues = new();
        private readonly Queue<GameplayEventData> _pendingGameplayEvents = new();
        private readonly Dictionary<int, ActiveGameplayEffect> _effectIndex = new();
        private readonly List<ActiveGameplayEffect> _effects = new();
        private readonly Stack<int> _freeEffectIds = new();
        private readonly List<ActiveGameplayEffect> _stepEffects = new();
        private readonly List<GameplayAbilitySpec> _abilities = new();
        private readonly Dictionary<GameplayAbilitySpecHandle, GameplayAbilitySpec> _abilityIndex = new();
        private readonly List<GameplayAbilityContext> _stepAbilities = new();
        private readonly List<GameplayAbilitySpecHandle> _eventAbilities = new();
        private readonly List<GameplayAbilityContext> _abilityCancellations = new();
        private readonly ReadOnlyCollection<ActiveGameplayEffect> _effectView;
        private readonly ReadOnlyCollection<GameplayAbilitySpec> _abilityView;
        private readonly List<AttributeModifier> _modifiers = new();
        private readonly List<KeyValuePair<AttributeId, AttributeValue>> _attributeChanges = new();
        private readonly Action _refreshPersistentEffects;
        private long _lastEffectGeneration;
        private int _lastEffectId;
        private long _lastAbilityId;
        private long _lastActivationId;
        private int _mutationDepth;
        private bool _dispatching;
        private bool _ticking;
        private bool _closing;
        private bool _disposed;

        public AbilitySystemCore(GameplayTagRegistry registry, AttributeSet attributes = null, int actorId = 0)
        {
            _tags = new GameplayTagCountContainer(registry);
            _attributes = attributes ?? new AttributeSet();
            _attributes.Attach(this);
            _refreshPersistentEffects = RefreshPersistentEffects;
            _tags.Changed += _refreshPersistentEffects;
            _effectView = _effects.AsReadOnly();
            _abilityView = _abilities.AsReadOnly();
            ActorId = actorId;
        }

        public int ActorId { get; }
        public GameplayTagCountContainer Tags { get { EnsureOpen(); return _tags; } }
        public AttributeSet Attributes { get { EnsureOpen(); return _attributes; } }
        public IReadOnlyList<ActiveGameplayEffect> ActiveEffects { get { EnsureOpen(); return _effectView; } }
        public IReadOnlyList<GameplayAbilitySpec> GrantedAbilities { get { EnsureOpen(); return _abilityView; } }
        public event Action<GameplayCueEvent> CueTriggered;
        internal IReadOnlyDictionary<AttributeId, AttributeValue> ExecutionAttributes => _attributes.Values;

        /// <summary>按施加和授予顺序推进步进开始时存在的效果及技能。</summary>
        public void Tick(float fixedDeltaTime)
        {
            EnsureRunning();
            Guard.PositiveFinite(fixedDeltaTime, nameof(fixedDeltaTime));
            if (_ticking || _mutationDepth != 0) throw new InvalidOperationException("不能嵌套推进玩法步长。");

            _ticking = true;
            try
            {
                _stepEffects.AddRange(_effects);
                foreach (GameplayAbilitySpec spec in _abilities)
                    if (spec.IsActive) _stepAbilities.Add(spec.Context);

                foreach (ActiveGameplayEffect effect in _stepEffects)
                {
                    using var mutation = BeginMutation();
                    if (TryGetEffect(effect.Handle, out _)) StepEffect(effect, fixedDeltaTime);
                }

                foreach (GameplayAbilityContext context in _stepAbilities)
                    if (context.IsActive) context.Spec.Ability.Tick(context, fixedDeltaTime);
            }
            catch
            {
                _pendingGameplayEvents.Clear();
                throw;
            }
            finally
            {
                _stepEffects.Clear();
                _stepAbilities.Clear();
                _ticking = false;
            }
            DispatchPending();
        }

        public void Dispose()
        {
            if (_disposed || _closing) return;
            if (_mutationDepth != 0 || _ticking)
                throw new InvalidOperationException("不能在玩法状态更新期间关闭宿主。");

            var errors = new List<Exception>();
            _closing = true;
            try
            {
                var abilities = _abilities.ToArray();
                for (int i = abilities.Length - 1; i >= 0; i--)
                {
                    try { FinishAbility(abilities[i].Context, true); }
                    catch (Exception exception) { errors.Add(exception); }
                }
                while (_effects.Count > 0)
                {
                    try
                    {
                        using var mutation = BeginMutation();
                        RemoveEffect(_effects[_effects.Count - 1]);
                    }
                    catch (Exception exception) { errors.Add(exception); }
                }
            }
            finally
            {
                _abilities.Clear();
                _abilityIndex.Clear();
                _tags.Close();
                _disposed = true;
                _closing = false;
                _pendingGameplayEvents.Clear();
                if (!_dispatching) CueTriggered = null;
            }
            if (errors.Count > 0) throw new AggregateException(errors);
        }

        private bool HasAll(ReadOnlySpan<GameplayTag> tags)
        {
            foreach (GameplayTag tag in tags)
                if (!_tags.HasTag(tag)) return false;
            return true;
        }

        private bool HasAny(ReadOnlySpan<GameplayTag> tags)
        {
            foreach (GameplayTag tag in tags)
                if (_tags.HasTag(tag)) return true;
            return false;
        }

        private bool MatchesAny(ReadOnlySpan<GameplayTag> candidates, ReadOnlySpan<GameplayTag> filters)
        {
            foreach (GameplayTag candidate in candidates)
                foreach (GameplayTag filter in filters)
                    if (_tags.Registry.MatchesTag(candidate, filter)) return true;
            return false;
        }

        private void ValidateTags(ReadOnlySpan<GameplayTag> tags)
        {
            foreach (GameplayTag tag in tags) _tags.Registry.Validate(tag);
        }

        private void EnsureOpen()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(AbilitySystemCore));
        }

        private void EnsureRunning()
        {
            if (_closing) throw new ObjectDisposedException(nameof(AbilitySystemCore));
            EnsureOpen();
        }

        private Mutation BeginMutation()
        {
            _mutationDepth++;
            return new Mutation(this);
        }

        private void EndMutation()
        {
            _mutationDepth--;
            DispatchPending();
        }

        private void DispatchPending()
        {
            if (_mutationDepth != 0 || _dispatching) return;
            if (_pendingCues.Count == 0 && (_ticking || _pendingGameplayEvents.Count == 0)) return;
            _dispatching = true;
            try
            {
                while (true)
                {
                    while (_pendingCues.Count > 0) CueTriggered?.Invoke(_pendingCues.Dequeue());
                    if (_ticking || _pendingGameplayEvents.Count == 0) break;
                    DispatchGameplayEvent(_pendingGameplayEvents.Dequeue());
                }
            }
            catch
            {
                _pendingCues.Clear();
                _pendingGameplayEvents.Clear();
                throw;
            }
            finally
            {
                _dispatching = false;
                if (_disposed) CueTriggered = null;
            }
        }

        /// <summary>将表现事件推迟到最外层状态更新完成之后。</summary>
        private readonly struct Mutation : IDisposable
        {
            private readonly AbilitySystemCore _system;
            internal Mutation(AbilitySystemCore system) => _system = system;
            public void Dispose() => _system.EndMutation();
        }
    }
}
