using System;
using LiteFramework.Core.Utils;

namespace LiteFramework.Core.Clock
{
    /// <summary>
    /// 按帧累积游戏时间并记录本帧步长。
    /// </summary>
    public sealed class GameClock : IGameClock
    {
        private float _timeScale = 1f;
        private float _maxDelta = 0.1f;

        public float TimeScale
        {
            get => _timeScale;
            set => _timeScale = Guard.NonNegativeFinite(value, nameof(value));
        }

        public float MaxDelta
        {
            get => _maxDelta;
            set => _maxDelta = Guard.PositiveFinite(value, nameof(value));
        }

        public bool Paused { get; set; }
        public double TotalSeconds { get; private set; }
        public float DeltaSeconds { get; private set; }
        public float UnscaledDeltaSeconds { get; private set; }

        public void Tick(float deltaTime)
        {
            float unscaled = Math.Min(Guard.NonNegativeFinite(deltaTime, nameof(deltaTime)), MaxDelta);
            double scaled = Paused ? 0d : (double)unscaled * TimeScale;
            if (scaled > float.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(deltaTime), "The scaled delta exceeds the range of a float.");
            UnscaledDeltaSeconds = unscaled;
            DeltaSeconds = (float)scaled;
            TotalSeconds += scaled;
        }
    }
}
