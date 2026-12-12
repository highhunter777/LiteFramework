using System;
using System.Collections.Generic;
using LiteFramework.Network.Contracts;

namespace LiteFramework.Network.Custom
{
    /// <summary>使用调用方提供的单调时刻统计近期探针往返时间和丢包。</summary>
    public sealed class NetworkQualityProbe
    {
        private readonly Dictionary<int, double> _pending = new Dictionary<int, double>();
        private readonly Queue<int> _results = new Queue<int>();
        private readonly int _windowSize;
        private int _lost;
        private int _latestRtt = -1;

        public NetworkQualityProbe(int windowSize = 32)
        {
            if (windowSize <= 0) throw new ArgumentOutOfRangeException(nameof(windowSize));
            _windowSize = windowSize;
        }

        public void RecordSent(int sequence, double nowMilliseconds)
        {
            ValidateTime(nowMilliseconds);
            _pending.Add(sequence, nowMilliseconds);
        }

        public bool RecordReply(int sequence, double nowMilliseconds)
        {
            ValidateTime(nowMilliseconds);
            if (!_pending.TryGetValue(sequence, out double sent)) return false;
            if (nowMilliseconds < sent) throw new ArgumentOutOfRangeException(nameof(nowMilliseconds));
            _pending.Remove(sequence);
            _latestRtt = (int)Math.Min(int.MaxValue, Math.Round(nowMilliseconds - sent));
            Record(false);
            return true;
        }

        public void Expire(double nowMilliseconds, double timeoutMilliseconds)
        {
            ValidateTime(nowMilliseconds);
            if (!(timeoutMilliseconds > 0) || double.IsInfinity(timeoutMilliseconds))
                throw new ArgumentOutOfRangeException(nameof(timeoutMilliseconds));

            List<int> expired = null;
            foreach (KeyValuePair<int, double> sample in _pending)
            {
                if (nowMilliseconds - sample.Value < timeoutMilliseconds) continue;
                (expired ??= new List<int>()).Add(sample.Key);
            }

            if (expired == null) return;
            foreach (int sequence in expired)
            {
                _pending.Remove(sequence);
                Record(true);
            }
        }

        public NetworkQualitySnapshot Snapshot(bool connected)
        {
            int loss = _results.Count == 0 ? -1 : (int)Math.Round(1000.0 * _lost / _results.Count);
            return new NetworkQualitySnapshot(_latestRtt, loss, connected);
        }

        public void Reset()
        {
            _pending.Clear();
            _results.Clear();
            _lost = 0;
            _latestRtt = -1;
        }

        private void Record(bool lost)
        {
            int result = lost ? 1 : 0;
            _results.Enqueue(result);
            _lost += result;
            if (_results.Count > _windowSize) _lost -= _results.Dequeue();
        }

        private static void ValidateTime(double time)
        {
            if (!(time >= 0) || double.IsInfinity(time)) throw new ArgumentOutOfRangeException(nameof(time));
        }
    }
}
