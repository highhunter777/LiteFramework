using System;
using LiteFramework.Core.Utils;

namespace LiteFramework.Core.Clock
{
    /// <summary>
    /// 累积经过时间并按固定步长推进模拟。
    /// </summary>
    public sealed class FixedStepClock
    {
        private double _accumulator;
        public float FixedDt { get; }
        public float MaxFrameDt { get; }
        public int MaxStepsPerFrame { get; }
        public float Accumulator => (float)_accumulator;
        public float Alpha => (float)(_accumulator / FixedDt);
        public long TotalSteps { get; private set; }

        public FixedStepClock(float fixedDt = 1f / 60f, float maxFrameDt = 0.25f, int maxStepsPerFrame = 8)
        {
            FixedDt = Guard.PositiveFinite(fixedDt, nameof(fixedDt));
            MaxFrameDt = Guard.PositiveFinite(maxFrameDt, nameof(maxFrameDt));
            if (maxFrameDt < fixedDt) throw new ArgumentOutOfRangeException(nameof(maxFrameDt));
            if (maxStepsPerFrame <= 0) throw new ArgumentOutOfRangeException(nameof(maxStepsPerFrame));
            MaxStepsPerFrame = maxStepsPerFrame;
        }

        public int Advance(float rawDeltaTime) => AdvanceCore(rawDeltaTime, null);

        public int Advance(float rawDeltaTime, Action<float> onStep) =>
            AdvanceCore(rawDeltaTime, onStep ?? throw new ArgumentNullException(nameof(onStep)));

        private int AdvanceCore(float rawDeltaTime, Action<float> onStep)
        {
            _accumulator += Math.Min(Guard.NonNegativeFinite(rawDeltaTime, nameof(rawDeltaTime)), MaxFrameDt);
            int steps = 0;
            while (_accumulator >= FixedDt && steps < MaxStepsPerFrame)
            {
                _accumulator -= FixedDt;
                steps++;
                TotalSteps++;
                onStep?.Invoke(FixedDt);
            }

            // 超出预算时丢弃完整步长，并保留插值余量。
            if (_accumulator >= FixedDt) _accumulator %= FixedDt;
            return steps;
        }

        public void Reset()
        {
            _accumulator = 0;
            TotalSteps = 0;
        }
    }
}
