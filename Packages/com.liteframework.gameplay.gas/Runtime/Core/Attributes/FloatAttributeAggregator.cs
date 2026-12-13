using System;
using System.Collections.Generic;

namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>支持基础覆盖、基础加成、乘算、最终加成和结果覆盖。</summary>
    public sealed class FloatAttributeAggregator : IAttributeAggregator
    {
        public float Aggregate(float baseValue, IReadOnlyList<AttributeModifier> modifiers)
        {
            if (modifiers == null) throw new ArgumentNullException(nameof(modifiers));
            float multiplier = 1f;
            float finalAdd = 0f;
            float? overrideValue = null;
            // 先确定有效基础值，保留 AddBase 按原有顺序逐项累加的浮点行为。
            for (int i = modifiers.Count - 1; i >= 0; i--)
            {
                AttributeModifier modifier = modifiers[i];
                if (modifier.Operation != AttributeModifierOp.OverrideBase) continue;
                baseValue = modifier.Magnitude;
                break;
            }
            for (int i = 0; i < modifiers.Count; i++)
            {
                AttributeModifier modifier = modifiers[i];
                switch (modifier.Operation)
                {
                    case AttributeModifierOp.AddBase: baseValue += modifier.Magnitude; break;
                    case AttributeModifierOp.Multiply: multiplier *= modifier.Magnitude; break;
                    case AttributeModifierOp.AddFinal: finalAdd += modifier.Magnitude; break;
                    case AttributeModifierOp.Override: overrideValue = modifier.Magnitude; break;
                    case AttributeModifierOp.OverrideBase: break;
                    default: throw new ArgumentOutOfRangeException(nameof(modifiers));
                }
            }
            return overrideValue ?? (baseValue * multiplier + finalAdd);
        }
    }
}
