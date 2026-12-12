using System;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Network.Contracts
{
    /// <summary>定义客户端消息会话，调用方通过帧更新推进连接与收发。</summary>
    public interface INetworkSession : IDisposable
    {
        ConnectionState State { get; }
        event Action<ConnectionState> StateChanged;
        event Action<int, ArraySegment<byte>, DeliveryMode> MessageReceived;

        Task ConnectAsync(NetworkEndpoint endpoint, CancellationToken cancellationToken = default);
        Task DisconnectAsync(CancellationToken cancellationToken = default);
        void Send(int messageId, ArraySegment<byte> payload, DeliveryMode mode);
        void Tick(float deltaTime);
    }
}
