using System;

namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>校验玩法配置和运算边界。</summary>
    internal static class GasValidation
    {
        internal static float Finite(float value, string name)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) throw new ArgumentOutOfRangeException(name);
            return value;
        }

        internal static GameplayTag[] CopyTags(GameplayTag[] tags)
        {
            if (tags == null || tags.Length == 0) return Array.Empty<GameplayTag>();
            var copy = (GameplayTag[])tags.Clone();
            for (int i = 0; i < copy.Length; i++)
            {
                if (!copy[i].IsValid) throw new ArgumentException("定义包含无效标签。", nameof(tags));
                for (int j = 0; j < i; j++)
                    if (copy[i] == copy[j]) throw new ArgumentException("定义包含重复标签。", nameof(tags));
            }
            return copy;
        }
    }
}
