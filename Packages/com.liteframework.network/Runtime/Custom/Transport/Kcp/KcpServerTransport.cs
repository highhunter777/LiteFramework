using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using kcp2k;
using LiteFramework.Network.Contracts;

namespace LiteFramework.Network.Custom
{
    /// <summary>提供可绑定系统分配端口的 KCP 服务端传输。</summary>
    public sealed class KcpServerTransport : INetworkServerTransport
    {
        private readonly KcpConfig _config;
        private readonly KcpServer _server;
        private readonly Dictionary<int, string> _addresses = new Dictionary<int, string>();
        private readonly Queue<Action> _notifications = new Queue<Action>();
        private bool _notifying;
        private bool _disposed;

        public KcpServerTransport(KcpTransportOptions options = null)
        {
            _config = (options ?? new KcpTransportOptions()).CreateConfig();
            _server = new KcpServer(Connected, Receive, Disconnected,
                (id, code, message) => _notifications.Enqueue(() => OnError?.Invoke(id, $"{code}: {message}")),
                _config);
        }

        public int BoundPort { get { ThrowIfDisposed(); return (_server.LocalEndPoint as IPEndPoint)?.Port ?? 0; } }
        public event Action<int> OnConnected;
        public event Action<int, ArraySegment<byte>, DeliveryMode> OnData;
        public event Action<int> OnDisconnected;
        public event Action<int, string> OnError;

        public void Start(int port)
        {
            ThrowIfDisposed();
            ushort bindPort = TransportArguments.ServerPort(port);
            if (_server.IsActive()) throw new InvalidOperationException("服务端已启动。");
            try { _server.Start(bindPort); }
            catch (SocketException error)
            {
                _server.Stop();
                OnError?.Invoke(0, error.Message);
                throw;
            }
        }

        public void Stop()
        {
            ThrowIfDisposed();
            Close();
            Notify();
        }

        private void Close()
        {
            try
            {
                foreach (int id in _addresses.Keys.ToArray()) _server.Disconnect(id);
            }
            finally
            {
                _server.Stop();
                _addresses.Clear();
            }
        }

        public void TickIncoming() { ThrowIfDisposed(); _server.TickIncoming(); Notify(); }
        public void TickOutgoing() { ThrowIfDisposed(); _server.TickOutgoing(); Notify(); }

        public void SendTo(int connectionId, ArraySegment<byte> data, DeliveryMode mode)
        {
            ThrowIfDisposed();
            KcpChannel channel = KcpTransportOptions.GetChannel(_config, data, mode);
            if (_addresses.ContainsKey(connectionId)) _server.Send(connectionId, data, channel);
            Notify();
        }

        public void Broadcast(ArraySegment<byte> data, DeliveryMode mode)
        {
            ThrowIfDisposed();
            KcpChannel channel = KcpTransportOptions.GetChannel(_config, data, mode);
            foreach (int id in _addresses.Keys.ToArray()) _server.Send(id, data, channel);
            Notify();
        }

        public void Disconnect(int connectionId)
        {
            ThrowIfDisposed();
            _server.Disconnect(connectionId);
            Notify();
        }

        public string GetRemoteAddress(int connectionId)
        {
            ThrowIfDisposed();
            return _addresses.TryGetValue(connectionId, out string address) ? address : string.Empty;
        }

        private void Connected(int id)
        {
            _addresses[id] = RemoteAddress.Normalize(_server.GetClientEndPoint(id));
            _notifications.Enqueue(() => OnConnected?.Invoke(id));
        }

        private void Disconnected(int id)
        {
            if (_addresses.Remove(id)) _notifications.Enqueue(() => OnDisconnected?.Invoke(id));
        }

        private void Receive(int id, ArraySegment<byte> data, KcpChannel channel)
        {
            if (OnData == null) return;
            var copy = new ArraySegment<byte>(data.AsSpan().ToArray());
            _notifications.Enqueue(() => OnData?.Invoke(id, copy, KcpTransportOptions.GetMode(channel)));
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
            try { Close(); }
            finally { _notifications.Clear(); }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(KcpServerTransport));
        }
    }
}
