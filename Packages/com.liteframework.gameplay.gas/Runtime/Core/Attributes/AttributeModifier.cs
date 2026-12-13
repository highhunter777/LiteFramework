using System;

namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>描述应用到一个属性的修饰操作和数值。</summary>
    public readonly struct AttributeModifier
    {
        public AttributeModifier(AttributeId attribute, AttributeModifierOp operation, float magnitude)
        {
            if (!attribute.IsValid) throw new ArgumentException("属性标识无效。", nameof(attribute));
            if (operation < AttributeModifierOp.AddBase || operation > AttributeModifierOp.OverrideBase)
                throw new ArgumentOutOfRangeException(nameof(operation));
            Attribute = attribute;
            Operation = operation;
            Magnitude = GasValidation.Finite(magnitude, nameof(magnitude));
        }

        public AttributeId Attribute { get; }
        public AttributeModifierOp Operation { get; }
        public float Magnitude { get; }
    }
}
