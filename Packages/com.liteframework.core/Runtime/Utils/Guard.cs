using System;

namespace LiteFramework.Core.Utils
{
    /// <summary>
    /// 集中校验必需的参数值。
    /// </summary>
    public static class Guard
    {
        public static float NonNegativeFinite(float value, string name)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value < 0f)
                throw new ArgumentOutOfRangeException(name, "Expected a finite non-negative value.");
            return value;
        }

        public static float PositiveFinite(float value, string name)
        {
            NonNegativeFinite(value, name);
            if (value == 0f) throw new ArgumentOutOfRangeException(name, "Expected a positive value.");
            return value;
        }
    }
}
