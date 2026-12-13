namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>规定属性修饰器的计算阶段。</summary>
    public enum AttributeModifierOp
    {
        /// <summary>在乘算前累加到有效基础值。</summary>
        AddBase,
        /// <summary>将各层倍率相乘，再应用到基础值与基础加成之和。</summary>
        Multiply,
        /// <summary>在乘算后累加。</summary>
        AddFinal,
        /// <summary>覆盖整次聚合结果，最后一个覆盖生效。</summary>
        Override,
        /// <summary>替换聚合时使用的基础值，最后一个基础覆盖生效。</summary>
        OverrideBase
    }
}
