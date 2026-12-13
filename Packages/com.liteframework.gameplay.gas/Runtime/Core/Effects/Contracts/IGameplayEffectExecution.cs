using System.Collections.Generic;

namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>在瞬时或周期执行中根据双方属性生成额外修饰器。</summary>
    public interface IGameplayEffectExecution
    {
        /// <summary>把结果追加到本次输出，预检和执行期间均只读输入且不保留输出集合。</summary>
        void Execute(in GameplayEffectExecutionContext context, ICollection<AttributeModifier> output);
    }

    /// <summary>提供本次公式执行所需的来源、目标和叠层输入。</summary>
    public readonly struct GameplayEffectExecutionContext
    {
        internal GameplayEffectExecutionContext(AbilitySystemCore source, AbilitySystemCore target, int stackCount,
            float magnitude, int contextId)
        {
            Source = source;
            Target = target;
            SourceId = source.ActorId;
            TargetId = target.ActorId;
            SourceAttributes = source.ExecutionAttributes;
            TargetAttributes = target.Attributes.Values;
            StackCount = stackCount;
            Magnitude = magnitude;
            ContextId = contextId;
        }

        public AbilitySystemCore Source { get; }
        public AbilitySystemCore Target { get; }

        public int SourceId { get; }
        public int TargetId { get; }
        public int StackCount { get; }
        public float Magnitude { get; }
        public int ContextId { get; }
        public IReadOnlyDictionary<AttributeId, AttributeValue> SourceAttributes { get; }
        public IReadOnlyDictionary<AttributeId, AttributeValue> TargetAttributes { get; }
    }
}
