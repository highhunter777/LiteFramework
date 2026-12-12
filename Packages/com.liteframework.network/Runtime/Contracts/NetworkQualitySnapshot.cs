using System;

namespace LiteFramework.Network.Contracts
{
    /// <summary>记录在线状态和最近的质量采样，缺失指标以 -1 表示。</summary>
    public readonly struct NetworkQualitySnapshot : IEquatable<NetworkQualitySnapshot>
    {
        private readonly int _encodedRtt;
        private readonly int _encodedLoss;

        public int RttMs => _encodedRtt - 1;
        public int LossPermille => _encodedLoss - 1;
        public bool Connected { get; }
        public bool HasSample => _encodedRtt != 0 || _encodedLoss != 0;

        public NetworkQualitySnapshot(int rttMs, int lossPermille, bool connected)
        {
            if (rttMs < -1) throw new ArgumentOutOfRangeException(nameof(rttMs));
            if (lossPermille < -1 || lossPermille > 1000) throw new ArgumentOutOfRangeException(nameof(lossPermille));
            _encodedRtt = unchecked(rttMs + 1);
            _encodedLoss = lossPermille + 1;
            Connected = connected;
        }

        public bool Equals(NetworkQualitySnapshot other) =>
            _encodedRtt == other._encodedRtt && _encodedLoss == other._encodedLoss && Connected == other.Connected;

        public override bool Equals(object obj) => obj is NetworkQualitySnapshot other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(_encodedRtt, _encodedLoss, Connected);
    }
}
