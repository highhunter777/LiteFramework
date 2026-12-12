using System;
using System.Security.Cryptography;
using LiteFramework.Network.Contracts;
using Protocol = LiteFramework.Network.Custom.SecureEnvelopeProtocol;

namespace LiteFramework.Network.Custom
{
    /// <summary>拥有底层客户端传输，并在双向认证后交付加密数据。</summary>
    public sealed class SecureEnvelopeClientTransport : INetworkClientTransport
    {
        private readonly INetworkClientTransport _inner;
        private readonly SecureEnvelopeOptions _options;
        private readonly byte[] _key;
        private SecureEnvelopePeer _peer;
        private bool _disposed;

        public SecureEnvelopeClientTransport(INetworkClientTransport inner, SecureEnvelopeOptions options)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _key = options.CopyKey();
            _inner.OnConnected += HandleConnected;
            _inner.OnData += HandleData;
            _inner.OnDisconnected += HandleDisconnected;
            _inner.OnError += ReportError;
        }

        public bool Connected { get { ThrowIfDisposed(); return _peer?.Connected == true; } }
        public event Action OnConnected;
        public event Action<ArraySegment<byte>, DeliveryMode> OnData;
        public event Action OnDisconnected;
        public event Action<string> OnError;

        public void Connect(string host, int port) { ThrowIfDisposed(); _inner.Connect(host, port); }
        public void Disconnect() { ThrowIfDisposed(); _inner.Disconnect(); }
        public void TickOutgoing() { ThrowIfDisposed(); _inner.TickOutgoing(); }

        public void TickIncoming()
        {
            ThrowIfDisposed();
            _inner.TickIncoming();
            if (_peer?.Expired == true) RejectHandshake("安全信封客户端认证超时。");
        }

        public void Send(ArraySegment<byte> data, DeliveryMode mode)
        {
            ThrowIfDisposed();
            TransportArguments.ValidatePayload(data, mode);
            if (_peer?.Connected == true) _inner.Send(_peer.Encrypt(data, mode), mode);
        }

        private void HandleConnected()
        {
            var peer = new SecureEnvelopePeer(_options) { ClientChallenge = Protocol.NewChallenge() };
            _peer?.Dispose();
            _peer = peer;
            SendHandshake(Protocol.Hello, peer);
        }

        private void HandleData(ArraySegment<byte> packet, DeliveryMode mode)
        {
            SecureEnvelopePeer peer = _peer;
            if (peer == null) return;
            if (peer.Connected)
            {
                if (peer.TryDecrypt(packet, mode, out ArraySegment<byte> payload, out string error))
                    OnData?.Invoke(payload, mode);
                else ReportError(error);
                return;
            }

            if (mode != DeliveryMode.ReliableOrdered) return;
            bool awaitingChallenge = peer.ServerChallenge == null;
            byte type = awaitingChallenge ? Protocol.Challenge : Protocol.Ready;
            if (!Protocol.TryReadHandshake(packet, mode, type, _key, peer.ClientChallenge, peer.ServerChallenge,
                out _, out byte[] server))
            {
                RejectHandshake("安全信封服务端认证失败。");
                return;
            }

            if (awaitingChallenge)
            {
                peer.ServerChallenge = server;
                SendHandshake(Protocol.Finish, peer);
                return;
            }

            peer.Establish(_key, client: true);
            OnConnected?.Invoke();
        }

        private void SendHandshake(byte type, SecureEnvelopePeer peer) =>
            _inner.Send(new ArraySegment<byte>(Protocol.Handshake(type, _key, peer.ClientChallenge, peer.ServerChallenge)),
                DeliveryMode.ReliableOrdered);

        private void RejectHandshake(string error)
        {
            SecureEnvelopePeer peer = _peer;
            try { ReportError(error); }
            finally
            {
                if (ReferenceEquals(_peer, peer) && !_disposed) _inner.Disconnect();
            }
        }

        private void HandleDisconnected()
        {
            _peer?.Dispose();
            _peer = null;
            OnDisconnected?.Invoke();
        }

        private void ReportError(string error) => OnError?.Invoke(error);

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _inner.OnConnected -= HandleConnected;
            _inner.OnData -= HandleData;
            _inner.OnDisconnected -= HandleDisconnected;
            _inner.OnError -= ReportError;
            _peer?.Dispose();
            _peer = null;
            CryptographicOperations.ZeroMemory(_key);
            _inner.Dispose();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(SecureEnvelopeClientTransport));
        }
    }
}
