using System;

namespace LiteFramework.Network.Custom
{
    /// <summary>配置内存链路使用的随机种子与两个方向各自的弱网条件。</summary>
    public sealed class InMemoryNetworkOptions
    {
        public int Seed { get; set; } = 1;
        public Link ClientToServer { get; set; } = new Link();
        public Link ServerToClient { get; set; } = new Link();

        /// <summary>配置单向延迟、抖动及不可靠包的丢失和乱序概率。</summary>
        public sealed class Link
        {
            public TimeSpan Latency { get; set; }
            public TimeSpan Jitter { get; set; }
            public double PacketLossRate { get; set; }
            public double ReorderRate { get; set; }
            public TimeSpan ReorderDelay { get; set; } = TimeSpan.FromMilliseconds(30);

            internal Link Snapshot()
            {
                if (Latency < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(Latency));
                if (Jitter < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(Jitter));
                if (ReorderDelay < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(ReorderDelay));
                if (!(PacketLossRate >= 0 && PacketLossRate <= 1))
                    throw new ArgumentOutOfRangeException(nameof(PacketLossRate));
                if (!(ReorderRate >= 0 && ReorderRate <= 1))
                    throw new ArgumentOutOfRangeException(nameof(ReorderRate));
                return (Link)MemberwiseClone();
            }
        }
    }
}
