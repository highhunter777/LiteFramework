namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>保存属性基础值及应用持续修饰器后的当前值。</summary>
    public readonly struct AttributeValue
    {
        public AttributeValue(float baseValue, float currentValue)
        {
            BaseValue = baseValue;
            CurrentValue = currentValue;
        }

        public float BaseValue { get; }
        public float CurrentValue { get; }
    }
}
