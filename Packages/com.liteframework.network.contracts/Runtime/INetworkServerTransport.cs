using System;

namespace LiteFramework.Network.Contracts
{
    /// <summary>定义由调用方逐帧驱动的服务端传输，接收数据须在回调返回前消费或复制。</summary>
    public interface INetworkServerTransport : IDisposable
    {
        int BoundPort { get; }
        event Action<int> OnConnected;
        event Action<int, ArraySegment<byte>, DeliveryMode> OnData;
        event Action<int> OnDisconnected;

        void Start(int port);
        void Stop();
        void TickIncoming();
        void TickOutgoing();
        void SendTo(int connectionId, ArraySegment<byte> data, DeliveryMode mode);
        void Broadcast(ArraySegment<byte> data, DeliveryMode mode);
        void Disconnect(int connectionId);
        string GetRemoteAddress(int connectionId);
    }
}
