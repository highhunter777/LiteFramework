using System;
using LiteFramework.Network.Contracts;

namespace LiteFramework.Network.Custom
{
    /// <summary>提供内存模拟链路的服务端端口。</summary>
    public sealed class InMemoryServerTransport : INetworkServerTransport
    {
        private readonly InMemoryNetworkPair _pair;
        private bool _disposed;

        internal InMemoryServerTransport(InMemoryNetworkPair pair) => _pair = pair;

        public int BoundPort { get { ThrowIfDisposed(); return _pair.Port; } }
        public event Action<int> OnConnected;
        public event Action<int, ArraySegment<byte>, DeliveryMode> OnData;
        public event Action<int> OnDisconnected;

        public void Start(int port) { ThrowIfDisposed(); _pair.Start(port); }
        public void Stop() { ThrowIfDisposed(); _pair.Stop(); }
        public void TickIncoming() { ThrowIfDisposed(); _pair.TickServer(); }
        public void TickOutgoing() => ThrowIfDisposed();

        public void SendTo(int connectionId, ArraySegment<byte> data, DeliveryMode mode)
        {
            ThrowIfDisposed();
            _pair.Send(false, connectionId, data, mode);
        }

        public void Broadcast(ArraySegment<byte> data, DeliveryMode mode) => SendTo(_pair.ConnectionId, data, mode);

        public void Disconnect(int connectionId)
        {
            ThrowIfDisposed();
            if (connectionId != 0 && connectionId == _pair.ConnectionId) _pair.CloseConnection();
        }

        public string GetRemoteAddress(int connectionId)
        {
            ThrowIfDisposed();
            return connectionId != 0 && connectionId == _pair.ConnectionId ? "127.0.0.1" : string.Empty;
        }

        internal void NotifyConnected(int id) => OnConnected?.Invoke(id);
        internal void NotifyData(int id, ArraySegment<byte> data, DeliveryMode mode) => OnData?.Invoke(id, data, mode);
        internal void NotifyDisconnected(int id) => OnDisconnected?.Invoke(id);

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _pair.Stop();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(InMemoryServerTransport));
        }
    }
}
