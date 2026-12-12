using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>保存显式声明的属性，并为效果执行及当前值变化提供钳制钩子。</summary>
    public class AttributeSet
    {
        private readonly IAttributeAggregator _aggregator;
        private readonly Dictionary<AttributeId, AttributeValue> _values = new();
        private readonly List<AttributeId> _order = new();
        private readonly Dictionary<AttributeId, List<AttributeModifier>> _persistent = new();
        private readonly List<AttributeModifier> _scratch = new();
        private readonly ReadOnlyDictionary<AttributeId, AttributeValue> _view;
        private AbilitySystemCore _owner;

        public AttributeSet(IAttributeAggregator aggregator = null)
        {
            _aggregator = aggregator ?? new FloatAttributeAggregator();
            _view = new ReadOnlyDictionary<AttributeId, AttributeValue>(_values);
        }

        public IReadOnlyDictionary<AttributeId, AttributeValue> Values => _view;

        public void Register(AttributeId attribute, float baseValue)
        {
            if (!attribute.IsValid) throw new ArgumentException("属性标识无效。", nameof(attribute));
            if (_values.ContainsKey(attribute)) throw new InvalidOperationException("属性已注册：" + attribute);
            AttributeValue value = MakeValue(attribute, baseValue, Array.Empty<AttributeModifier>());
            _values.Add(attribute, value);
            _order.Add(attribute);
        }

        public AttributeValue Get(AttributeId attribute) => _values[attribute];

        public void SetBaseValue(AttributeId attribute, float baseValue)
        {
            Require(attribute);
            _values[attribute] = MakeValue(attribute, baseValue, Persistent(attribute));
        }

        /// <summary>在写入当前值前应用业务约束。</summary>
        protected virtual float PreAttributeChange(AttributeId attribute, float currentValue) => currentValue;

        /// <summary>在瞬时或周期效果提交基础值时应用业务约束。</summary>
        protected virtual float PostEffectExecute(AttributeId attribute, float baseValue) => baseValue;

        internal void Attach(AbilitySystemCore owner)
        {
            if (_owner != null) throw new InvalidOperationException("属性集已由其他宿主管理。");
            _owner = owner;
        }

        internal void Require(AttributeId attribute)
        {
            if (!_values.ContainsKey(attribute))
                throw new ArgumentException("属性未注册：" + attribute, nameof(attribute));
        }

        internal void RebuildPersistent(List<ActiveGameplayEffect> effects)
        {
            foreach (List<AttributeModifier> modifiers in _persistent.Values) modifiers.Clear();
            foreach (ActiveGameplayEffect effect in effects)
            {
                if (effect.IsSuspended || effect.Definition.Period > 0f) continue;
                foreach (AttributeModifier modifier in effect.Definition.Modifiers)
                {
                    if (!_persistent.TryGetValue(modifier.Attribute, out List<AttributeModifier> modifiers))
                    {
                        modifiers = new List<AttributeModifier>();
                        _persistent.Add(modifier.Attribute, modifiers);
                    }
                    for (int stack = 0; stack < effect.StackCount; stack++) modifiers.Add(modifier);
                }
            }
            foreach (AttributeId attribute in _order)
                _values[attribute] = MakeValue(attribute, _values[attribute].BaseValue, Persistent(attribute));
        }

        internal bool TryPrepare(List<AttributeModifier> modifiers, bool checkAffordability,
            List<KeyValuePair<AttributeId, AttributeValue>> changes)
        {
            changes.Clear();
            foreach (AttributeId attribute in _order)
            {
                _scratch.Clear();
                foreach (AttributeModifier modifier in modifiers)
                    if (modifier.Attribute == attribute) _scratch.Add(modifier);
                if (_scratch.Count == 0) continue;

                float baseValue = _aggregator.Aggregate(_values[attribute].BaseValue, _scratch);
                IReadOnlyList<AttributeModifier> persistent = Persistent(attribute);
                if (checkAffordability && (baseValue < 0f ||
                    (persistent.Count > 0 && _aggregator.Aggregate(baseValue, persistent) < 0f)))
                    return false;
                baseValue = PostEffectExecute(attribute, baseValue);
                changes.Add(new KeyValuePair<AttributeId, AttributeValue>(
                    attribute, MakeValue(attribute, baseValue, persistent)));
            }
            return true;
        }

        internal void Commit(List<KeyValuePair<AttributeId, AttributeValue>> changes)
        {
            foreach (KeyValuePair<AttributeId, AttributeValue> change in changes)
                _values[change.Key] = change.Value;
        }

        private IReadOnlyList<AttributeModifier> Persistent(AttributeId attribute) =>
            _persistent.TryGetValue(attribute, out List<AttributeModifier> list) ? list : Array.Empty<AttributeModifier>();

        private AttributeValue MakeValue(AttributeId attribute, float baseValue, IReadOnlyList<AttributeModifier> modifiers)
        {
            GasValidation.Finite(baseValue, nameof(baseValue));
            float current = modifiers.Count == 0 ? baseValue : _aggregator.Aggregate(baseValue, modifiers);
            return new AttributeValue(baseValue, GasValidation.Finite(PreAttributeChange(attribute, current), nameof(current)));
        }
    }
}
