using System;
using System.Collections.Generic;

namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>使用标准浮点运算分段聚合属性，同段覆盖按最后应用者生效。</summary>
    public sealed class FloatAttributeAggregator : IAttributeAggregator
    {
        public float Aggregate(float baseValue, IReadOnlyList<AttributeModifier> modifiers)
        {
            if (modifiers == null) throw new ArgumentNullException(nameof(modifiers));
            float multiplier = 1f;
            float finalAdd = 0f;
            float? overrideValue = null;
            for (int i = 0; i < modifiers.Count; i++)
            {
                AttributeModifier modifier = modifiers[i];
                switch (modifier.Operation)
                {
                    case AttributeModifierOp.AddBase: baseValue += modifier.Magnitude; break;
                    case AttributeModifierOp.Multiply: multiplier *= modifier.Magnitude; break;
                    case AttributeModifierOp.AddFinal: finalAdd += modifier.Magnitude; break;
                    case AttributeModifierOp.Override: overrideValue = modifier.Magnitude; break;
                    default: throw new ArgumentOutOfRangeException(nameof(modifiers));
                }
            }
            return overrideValue ?? (baseValue * multiplier + finalAdd);
        }
    }
}
