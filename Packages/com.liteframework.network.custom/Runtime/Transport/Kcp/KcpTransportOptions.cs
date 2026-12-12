using System;
using kcp2k;
using LiteFramework.Network.Contracts;

namespace LiteFramework.Network.Custom
{
    /// <summary>配置 KCP 的套接字模式、超时、窗口与报文大小。</summary>
    public sealed class KcpTransportOptions
    {
        public bool DualMode { get; set; } = true;
        public int Mtu { get; set; } = Kcp.MTU_DEF;
        public int TimeoutMilliseconds { get; set; } = KcpPeer.DEFAULT_TIMEOUT;
        public uint IntervalMilliseconds { get; set; } = 10;
        public uint SendWindowSize { get; set; } = Kcp.WND_SND;
        public uint ReceiveWindowSize { get; set; } = Kcp.WND_RCV;
        public int FastResend { get; set; } = 2;

        internal KcpConfig CreateConfig()
        {
            if (Mtu < 100 || Mtu > 65507) throw new ArgumentOutOfRangeException(nameof(Mtu));
            if (TimeoutMilliseconds <= 0) throw new ArgumentOutOfRangeException(nameof(TimeoutMilliseconds));
            if (IntervalMilliseconds < 10 || IntervalMilliseconds > 5000)
                throw new ArgumentOutOfRangeException(nameof(IntervalMilliseconds));
            if (SendWindowSize == 0 || SendWindowSize > ushort.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(SendWindowSize));
            if (ReceiveWindowSize < Kcp.WND_RCV || ReceiveWindowSize > ushort.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(ReceiveWindowSize));
            if (FastResend < 0) throw new ArgumentOutOfRangeException(nameof(FastResend));

            return new KcpConfig(DualMode: DualMode, Mtu: Mtu, Timeout: TimeoutMilliseconds,
                Interval: IntervalMilliseconds, SendWindowSize: SendWindowSize,
                ReceiveWindowSize: ReceiveWindowSize, FastResend: FastResend);
        }

        internal static KcpChannel GetChannel(KcpConfig config, ArraySegment<byte> data, DeliveryMode mode)
        {
            TransportArguments.ValidatePayload(data, mode);
            bool reliable = mode == DeliveryMode.ReliableOrdered;
            int limit = reliable ? KcpPeer.ReliableMaxMessageSize(config.Mtu, config.ReceiveWindowSize)
                : KcpPeer.UnreliableMaxMessageSize(config.Mtu);
            if (data.Count == 0 || data.Count > limit)
                throw new ArgumentOutOfRangeException(nameof(data), $"KCP 负载长度必须在 1 至 {limit} 字节之间。");
            return reliable ? KcpChannel.Reliable : KcpChannel.Unreliable;
        }

        internal static DeliveryMode GetMode(KcpChannel channel) =>
            channel == KcpChannel.Reliable ? DeliveryMode.ReliableOrdered : DeliveryMode.Unreliable;
    }
}
