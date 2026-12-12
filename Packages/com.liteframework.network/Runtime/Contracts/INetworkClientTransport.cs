using System;

namespace LiteFramework.Network.Contracts
{
    /// <summary>定义由调用方逐帧驱动的客户端传输，接收数据须在回调返回前消费或复制。</summary>
    public interface INetworkClientTransport : IDisposable
    {
        bool Connected { get; }
        event Action OnConnected;
        event Action<ArraySegment<byte>, DeliveryMode> OnData;
        event Action OnDisconnected;
        event Action<string> OnError;

        void Connect(string host, int port);
        void Disconnect();
        void TickIncoming();
        void TickOutgoing();
        void Send(ArraySegment<byte> data, DeliveryMode mode);
    }
}
