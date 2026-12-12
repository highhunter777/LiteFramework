using System;

namespace LiteFramework.Network.Custom
{
    /// <summary>配置会话时限、心跳、探针和自动重连退避。</summary>
    public sealed class CustomNetworkSessionOptions
    {
        public TimeSpan HeartbeatInterval { get; set; } = TimeSpan.FromSeconds(1);
        public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromSeconds(5);
        public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(5);
        public TimeSpan ProbeInterval { get; set; } = TimeSpan.FromSeconds(1);
        public TimeSpan ProbeTimeout { get; set; } = TimeSpan.FromSeconds(2);
        public int ProbeWindowSize { get; set; } = 32;
        public bool AutoReconnect { get; set; } = true;
        public TimeSpan InitialReconnectDelay { get; set; } = TimeSpan.FromMilliseconds(250);
        public TimeSpan MaxReconnectDelay { get; set; } = TimeSpan.FromSeconds(8);

        internal CustomNetworkSessionOptions Snapshot()
        {
            if (HeartbeatInterval <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(HeartbeatInterval));
            if (IdleTimeout <= HeartbeatInterval) throw new ArgumentOutOfRangeException(nameof(IdleTimeout));
            if (ConnectTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(ConnectTimeout));
            if (ProbeInterval <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(ProbeInterval));
            if (ProbeTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(ProbeTimeout));
            if (ProbeWindowSize <= 0) throw new ArgumentOutOfRangeException(nameof(ProbeWindowSize));
            if (InitialReconnectDelay <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(InitialReconnectDelay));
            if (MaxReconnectDelay < InitialReconnectDelay) throw new ArgumentOutOfRangeException(nameof(MaxReconnectDelay));
            return (CustomNetworkSessionOptions)MemberwiseClone();
        }
    }
}
