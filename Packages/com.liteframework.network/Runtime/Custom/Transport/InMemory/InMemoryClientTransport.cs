using System;
using LiteFramework.Network.Contracts;

namespace LiteFramework.Network.Custom
{
    /// <summary>提供内存模拟链路的客户端端口。</summary>
    public sealed class InMemoryClientTransport : INetworkClientTransport
    {
        private readonly InMemoryNetworkPair _pair;
        private bool _disposed;

        internal InMemoryClientTransport(InMemoryNetworkPair pair) => _pair = pair;

        public bool Connected { get { ThrowIfDisposed(); return _pair.ConnectionId != 0; } }
        public event Action OnConnected;
        public event Action<ArraySegment<byte>, DeliveryMode> OnData;
        public event Action OnDisconnected;
        public event Action<string> OnError;

        public void Connect(string host, int port)
        {
            ThrowIfDisposed();
            _pair.Connect(new NetworkEndpoint(host, port));
        }

        public void Disconnect() { ThrowIfDisposed(); _pair.CloseConnection(); }
        public void TickIncoming() { ThrowIfDisposed(); _pair.TickClient(); }
        public void TickOutgoing() => ThrowIfDisposed();

        public void Send(ArraySegment<byte> data, DeliveryMode mode)
        {
            ThrowIfDisposed();
            _pair.Send(true, _pair.ConnectionId, data, mode);
        }

        internal void NotifyConnected() => OnConnected?.Invoke();
        internal void NotifyData(ArraySegment<byte> data, DeliveryMode mode) => OnData?.Invoke(data, mode);
        internal void NotifyDisconnected() => OnDisconnected?.Invoke();

        internal void NotifyConnectionFailed(string error)
        {
            try { OnError?.Invoke(error); }
            finally { NotifyDisconnected(); }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _pair.CloseConnection();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(InMemoryClientTransport));
        }
    }
}
