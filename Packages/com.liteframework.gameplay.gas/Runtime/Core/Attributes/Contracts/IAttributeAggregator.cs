using System.Collections.Generic;

namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>定义单个属性的聚合算法，可实现自定义量化。</summary>
    public interface IAttributeAggregator
    {
        /// <summary>按应用顺序读取同一属性的修饰器，调用结束后不保留该集合。</summary>
        float Aggregate(float baseValue, IReadOnlyList<AttributeModifier> modifiers);
    }
}
