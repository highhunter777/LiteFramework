// Responsibility: Advances deterministic simulation using bounded fixed time steps.
using System;

namespace LiteFramework.Core.Simulation
{
    /// <summary>
    /// M2.1 生产级实现（Training.Core 纯 C#）：固定时间步长累加器。
    /// </summary>
    public sealed class FixedStepClock
    {
        public float FixedDt { get; }
        public float MaxFrameDt { get; }
        public int MaxStepsPerFrame { get; }
        public float Accumulator { get; private set; }
        public float Alpha { get; private set; }
        public long TotalSteps { get; private set; }

        public FixedStepClock(float fixedDt = 1f / 60f, float maxFrameDt = 0.25f, int maxStepsPerFrame = 8)
        {
            if (fixedDt <= 0f || float.IsNaN(fixedDt) || float.IsInfinity(fixedDt))
                throw new ArgumentOutOfRangeException(nameof(fixedDt), "fixedDt must be a finite positive number.");

            if (maxFrameDt < fixedDt || float.IsNaN(maxFrameDt) || float.IsInfinity(maxFrameDt))
                throw new ArgumentOutOfRangeException(nameof(maxFrameDt), "maxFrameDt must be finite and >= fixedDt.");

            if (maxStepsPerFrame <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxStepsPerFrame), "maxStepsPerFrame must be > 0.");

            FixedDt = fixedDt;
            MaxFrameDt = maxFrameDt;
            MaxStepsPerFrame = maxStepsPerFrame;
        }

        public int Advance(float rawDeltaTime, Action<float> onStep)
        {
            if (onStep == null)
                throw new ArgumentNullException(nameof(onStep));

            // 注意：0f 是合法的（Time.timeScale == 0 暂停时 Update 仍会传入 0f）
            if (rawDeltaTime < 0f || float.IsNaN(rawDeltaTime) || float.IsInfinity(rawDeltaTime))
                throw new ArgumentOutOfRangeException(nameof(rawDeltaTime), "rawDeltaTime must be finite and >= 0.");

            // 必须是 += 累加，否则高帧率（如 120 FPS，dt < FixedDt）永远无法步进！
            float clampedDt = rawDeltaTime > MaxFrameDt ? MaxFrameDt : rawDeltaTime;
            Accumulator += clampedDt;

            int steps = 0;
            while (Accumulator >= FixedDt && steps < MaxStepsPerFrame)
            {
                Accumulator -= FixedDt;
                steps++;
                TotalSteps++;
                onStep(FixedDt);
            }

            // 触发单帧最大步数保护时丢弃多余积压，防止螺旋死亡并保证 Alpha 严格落在 [0, 1)
            if (steps == MaxStepsPerFrame && Accumulator >= FixedDt)
            {
                Accumulator = 0f;
            }

            Alpha = Accumulator / FixedDt;
            return steps;
        }

        public void Reset()
        {
            Accumulator = 0f;
            Alpha = 0f;
            TotalSteps = 0;
        }
    }
}
