using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using LiteFramework.Network.Contracts;
using Protocol = LiteFramework.Network.Custom.SecureEnvelopeProtocol;

namespace LiteFramework.Network.Custom
{
    /// <summary>拥有底层服务端传输，按连接分别认证、加密并防止重放。</summary>
    public sealed class SecureEnvelopeServerTransport : INetworkServerTransport
    {
        private readonly INetworkServerTransport _inner;
        private readonly SecureEnvelopeOptions _options;
        private readonly byte[] _key;
        private readonly Dictionary<int, SecureEnvelopePeer> _peers = new Dictionary<int, SecureEnvelopePeer>();
        private bool _disposed;

        public SecureEnvelopeServerTransport(INetworkServerTransport inner, SecureEnvelopeOptions options)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _key = options.CopyKey();
            _inner.OnConnected += HandleConnected;
            _inner.OnData += HandleData;
            _inner.OnDisconnected += HandleDisconnected;
        }

        public int BoundPort { get { ThrowIfDisposed(); return _inner.BoundPort; } }
        public event Action<int> OnConnected;
        public event Action<int, ArraySegment<byte>, DeliveryMode> OnData;
        public event Action<int> OnDisconnected;
        public event Action<int, string> OnError;

        public void Start(int port) { ThrowIfDisposed(); _inner.Start(port); }
        public void Disconnect(int connectionId) { ThrowIfDisposed(); _inner.Disconnect(connectionId); }
        public void TickOutgoing() { ThrowIfDisposed(); _inner.TickOutgoing(); }

        public void Stop()
        {
            ThrowIfDisposed();
            try { _inner.Stop(); }
            finally { ClearPeers(); }
        }

        public void TickIncoming()
        {
            ThrowIfDisposed();
            _inner.TickIncoming();
            foreach (int id in _peers.Where(entry => entry.Value.Expired).Select(entry => entry.Key).ToArray())
            {
                if (_peers.TryGetValue(id, out SecureEnvelopePeer peer) && peer.Expired)
                    RejectHandshake(id, peer, "安全信封服务端认证超时。");
            }
        }

        public void SendTo(int connectionId, ArraySegment<byte> data, DeliveryMode mode)
        {
            ThrowIfDisposed();
            TransportArguments.ValidatePayload(data, mode);
            if (_peers.TryGetValue(connectionId, out SecureEnvelopePeer peer) && peer.Connected)
                _inner.SendTo(connectionId, peer.Encrypt(data, mode), mode);
        }

        public void Broadcast(ArraySegment<byte> data, DeliveryMode mode)
        {
            ThrowIfDisposed();
            TransportArguments.ValidatePayload(data, mode);
            foreach (int id in _peers.Keys.ToArray()) SendTo(id, data, mode);
        }

        public string GetRemoteAddress(int connectionId)
        {
            ThrowIfDisposed();
            return _peers.TryGetValue(connectionId, out SecureEnvelopePeer peer) && peer.Connected
                ? _inner.GetRemoteAddress(connectionId) : string.Empty;
        }

        private void HandleConnected(int id) => _peers.Add(id, new SecureEnvelopePeer(_options));

        private void HandleDisconnected(int id)
        {
            if (!_peers.TryGetValue(id, out SecureEnvelopePeer peer)) return;
            _peers.Remove(id);
            bool notify = peer.Connected;
            peer.Dispose();
            if (notify) OnDisconnected?.Invoke(id);
        }

        private void HandleData(int id, ArraySegment<byte> packet, DeliveryMode mode)
        {
            if (!_peers.TryGetValue(id, out SecureEnvelopePeer peer)) return;
            if (peer.Connected)
            {
                if (peer.TryDecrypt(packet, mode, out ArraySegment<byte> payload, out string error))
                    OnData?.Invoke(id, payload, mode);
                else OnError?.Invoke(id, error);
                return;
            }

            if (mode != DeliveryMode.ReliableOrdered) return;
            bool awaitingHello = peer.ClientChallenge == null;
            byte type = awaitingHello ? Protocol.Hello : Protocol.Finish;
            if (!Protocol.TryReadHandshake(packet, mode, type, _key, peer.ClientChallenge, peer.ServerChallenge,
                out byte[] client, out _))
            {
                RejectHandshake(id, peer, "安全信封客户端认证失败。");
                return;
            }

            if (awaitingHello)
            {
                peer.ClientChallenge = client;
                peer.ServerChallenge = Protocol.NewChallenge();
                SendHandshake(id, Protocol.Challenge, peer);
                return;
            }

            peer.Establish(_key, client: false);
            SendHandshake(id, Protocol.Ready, peer);
            if (_peers.TryGetValue(id, out SecureEnvelopePeer current) && ReferenceEquals(peer, current))
                OnConnected?.Invoke(id);
        }

        private void SendHandshake(int id, byte type, SecureEnvelopePeer peer) =>
            _inner.SendTo(id, new ArraySegment<byte>(Protocol.Handshake(type, _key, peer.ClientChallenge, peer.ServerChallenge)),
                DeliveryMode.ReliableOrdered);

        private void RejectHandshake(int id, SecureEnvelopePeer peer, string error)
        {
            try { OnError?.Invoke(id, error); }
            finally
            {
                if (_peers.TryGetValue(id, out SecureEnvelopePeer current) && ReferenceEquals(peer, current))
                    _inner.Disconnect(id);
            }
        }

        private void ClearPeers()
        {
            foreach (SecureEnvelopePeer peer in _peers.Values) peer.Dispose();
            _peers.Clear();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _inner.OnConnected -= HandleConnected;
            _inner.OnData -= HandleData;
            _inner.OnDisconnected -= HandleDisconnected;
            ClearPeers();
            CryptographicOperations.ZeroMemory(_key);
            _inner.Dispose();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(SecureEnvelopeServerTransport));
        }
    }
}
