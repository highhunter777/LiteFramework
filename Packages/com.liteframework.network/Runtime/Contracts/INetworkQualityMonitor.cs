using System;

namespace LiteFramework.Network.Contracts
{
    /// <summary>公开连接质量快照及其变化通知。</summary>
    public interface INetworkQualityMonitor
    {
        NetworkQualitySnapshot CurrentQuality { get; }
        event Action<NetworkQualitySnapshot> QualityUpdated;
    }
}
