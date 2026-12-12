using System;
using System.Collections.Generic;
using System.Net.Sockets;
using kcp2k;
using LiteFramework.Network.Contracts;

namespace LiteFramework.Network.Custom
{
    /// <summary>将 kcp2k 客户端接入框架传输契约。</summary>
    public sealed class KcpClientTransport : INetworkClientTransport
    {
        private readonly KcpConfig _config;
        private readonly Queue<Action> _notifications = new Queue<Action>();
        private KcpClient _client;
        private bool _disposed;
        private bool _notifying;

        public KcpClientTransport(KcpTransportOptions options = null) =>
            _config = (options ?? new KcpTransportOptions()).CreateConfig();

        public bool Connected { get { ThrowIfDisposed(); return _client?.connected == true; } }
        public event Action OnConnected;
        public event Action<ArraySegment<byte>, DeliveryMode> OnData;
        public event Action OnDisconnected;
        public event Action<string> OnError;

        public void Connect(string host, int port)
        {
            ThrowIfDisposed();
            var endpoint = new NetworkEndpoint(host, port);
            if (_client != null) throw new InvalidOperationException("客户端已有连接。");

            var client = new KcpClient(
                () => _notifications.Enqueue(() => OnConnected?.Invoke()),
                Receive,
                () =>
                {
                    _client = null;
                    _notifications.Enqueue(() => OnDisconnected?.Invoke());
                },
                (code, message) => _notifications.Enqueue(() => OnError?.Invoke($"{code}: {message}")),
                _config);
            _client = client;
            try { client.Connect(endpoint.Host, (ushort)endpoint.Port); }
            catch (SocketException error)
            {
                _notifications.Enqueue(() => OnError?.Invoke(error.Message));
                client.Disconnect();
            }
            Notify();
        }

        private void Receive(ArraySegment<byte> data, KcpChannel channel)
        {
            if (OnData == null) return;
            var copy = new ArraySegment<byte>(data.AsSpan().ToArray());
            _notifications.Enqueue(() => OnData?.Invoke(copy, KcpTransportOptions.GetMode(channel)));
        }

        public void Disconnect()
        {
            ThrowIfDisposed();
            _client?.Disconnect();
            Notify();
        }

        public void TickIncoming() { ThrowIfDisposed(); _client?.TickIncoming(); Notify(); }
        public void TickOutgoing() { ThrowIfDisposed(); _client?.TickOutgoing(); Notify(); }

        public void Send(ArraySegment<byte> data, DeliveryMode mode)
        {
            ThrowIfDisposed();
            KcpChannel channel = KcpTransportOptions.GetChannel(_config, data, mode);
            if (_client?.connected == true) _client.Send(data, channel);
            Notify();
        }

        private void Notify()
        {
            if (_notifying) return;
            _notifying = true;
            try
            {
                while (_notifications.Count != 0) _notifications.Dequeue().Invoke();
            }
            finally { _notifying = false; }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _client?.Disconnect();
            _notifications.Clear();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(KcpClientTransport));
        }
    }
}
