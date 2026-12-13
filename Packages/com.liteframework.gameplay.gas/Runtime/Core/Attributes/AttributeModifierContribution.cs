namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>一条持续修饰器的配置及层数，可按顺序展开后重放聚合。</summary>
    public readonly struct AttributeModifierContribution
    {
        internal AttributeModifierContribution(ActiveGameplayEffect effect, in AttributeModifier modifier)
        {
            EffectHandle = effect.Handle;
            Definition = effect.Definition;
            Modifier = modifier;
            StackCount = effect.StackCount;
        }

        public ActiveGameplayEffectHandle EffectHandle { get; }
        public GameplayEffectDefinition Definition { get; }
        public AttributeModifier Modifier { get; }
        public AttributeModifierOp Operation => Modifier.Operation;
        public float MagnitudePerStack => Modifier.Magnitude;
        public int StackCount { get; }

        /// <summary>标准聚合器中，此条修饰器单独按层叠加的加数、倍率或覆盖值。</summary>
        public float StackedMagnitude
        {
            get
            {
                float magnitude = MagnitudePerStack;
                switch (Operation)
                {
                    case AttributeModifierOp.AddBase:
                    case AttributeModifierOp.AddFinal:
                        float sum = 0f;
                        for (int i = 0; i < StackCount; i++) sum += magnitude;
                        return sum;
                    case AttributeModifierOp.Multiply:
                        float product = 1f;
                        for (int i = 0; i < StackCount; i++) product *= magnitude;
                        return product;
                    default:
                        return magnitude;
                }
            }
        }
    }
}
