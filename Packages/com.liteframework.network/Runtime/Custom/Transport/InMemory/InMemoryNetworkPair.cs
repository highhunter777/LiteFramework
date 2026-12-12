using System;
using System.Collections.Generic;
using LiteFramework.Network.Contracts;

namespace LiteFramework.Network.Custom
{
    /// <summary>在调用方推进的虚拟时钟上运行一对内存传输。</summary>
    public sealed class InMemoryNetworkPair : IDisposable
    {
        private const int DynamicPort = 49152;
        private readonly Direction _toServer;
        private readonly Direction _toClient;
        private double _now;
        private int _lastConnectionId;
        private bool _pending;
        private bool _disposed;

        public InMemoryClientTransport Client { get; }
        public InMemoryServerTransport Server { get; }
        internal int Port { get; private set; }
        internal int ConnectionId { get; private set; }

        public InMemoryNetworkPair(InMemoryNetworkOptions options = null)
        {
            options ??= new InMemoryNetworkOptions();
            _toServer = new Direction(options.ClientToServer ?? throw new ArgumentNullException(nameof(options.ClientToServer)), options.Seed);
            _toClient = new Direction(options.ServerToClient ?? throw new ArgumentNullException(nameof(options.ServerToClient)), ~options.Seed);
            Client = new InMemoryClientTransport(this);
            Server = new InMemoryServerTransport(this);
        }

        public void AdvanceTime(TimeSpan deltaTime)
        {
            ThrowIfDisposed();
            if (deltaTime < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(deltaTime));
            _now += deltaTime.TotalMilliseconds;
        }

        public void InjectDisconnect()
        {
            ThrowIfDisposed();
            CloseConnection();
        }

        internal void Start(int port)
        {
            TransportArguments.ServerPort(port);
            if (Port != 0) throw new InvalidOperationException("服务端已启动。");
            Port = port == 0 ? DynamicPort : port;
        }

        internal void Stop()
        {
            Port = 0;
            CloseConnection();
        }

        internal void Connect(NetworkEndpoint endpoint)
        {
            if (_pending || ConnectionId != 0) throw new InvalidOperationException("客户端已有连接。");
            if (Port != endpoint.Port)
            {
                Client.NotifyConnectionFailed("内存服务端未在目标端口监听。");
                return;
            }

            _pending = true;
        }

        internal void CloseConnection()
        {
            bool hadPending = _pending;
            _pending = false;
            int previous = ConnectionId;
            ConnectionId = 0;
            _toServer.Clear();
            _toClient.Clear();
            if (previous == 0 && !hadPending) return;

            try
            {
                if (previous != 0) Server.NotifyDisconnected(previous);
            }
            finally
            {
                Client.NotifyDisconnected();
            }
        }

        internal void TickClient()
        {
            if (_pending)
            {
                _pending = false;
                int id = checked(++_lastConnectionId);
                ConnectionId = id;
                Server.NotifyConnected(id);
                if (ConnectionId == id) Client.NotifyConnected();
            }

            int current = ConnectionId;
            if (current != 0) _toClient.Deliver(_now, (data, mode) =>
            {
                if (ConnectionId == current) Client.NotifyData(data, mode);
            });
        }

        internal void TickServer()
        {
            int current = ConnectionId;
            if (current != 0) _toServer.Deliver(_now, (data, mode) =>
            {
                if (ConnectionId == current) Server.NotifyData(current, data, mode);
            });
        }

        internal void Send(bool fromClient, int connectionId, ArraySegment<byte> data, DeliveryMode mode)
        {
            TransportArguments.ValidatePayload(data, mode);
            if (ConnectionId == 0 || connectionId != ConnectionId) return;
            (fromClient ? _toServer : _toClient).Enqueue(_now, data, mode);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { Client.Dispose(); }
            finally { Server.Dispose(); }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(InMemoryNetworkPair));
        }

        /// <summary>为一个方向按模拟到达时刻排队，并保持可靠消息的发送顺序。</summary>
        private sealed class Direction
        {
            private readonly InMemoryNetworkOptions.Link _options;
            private readonly Random _random;
            private readonly List<Packet> _pending = new List<Packet>();
            private double _reliableDue;
            private long _order;

            internal Direction(InMemoryNetworkOptions.Link options, int seed)
            {
                _options = options.Snapshot();
                _random = new Random(seed);
            }

            internal void Enqueue(double now, ArraySegment<byte> data, DeliveryMode mode)
            {
                bool unreliable = mode == DeliveryMode.Unreliable;
                if (unreliable && _random.NextDouble() < _options.PacketLossRate) return;

                double jitter = (_random.NextDouble() * 2 - 1) * _options.Jitter.TotalMilliseconds;
                double due = now + Math.Max(0, _options.Latency.TotalMilliseconds + jitter);
                if (unreliable)
                {
                    if (_random.NextDouble() < _options.ReorderRate) due += _options.ReorderDelay.TotalMilliseconds;
                }
                else
                {
                    due = _reliableDue = Math.Max(due, _reliableDue);
                }

                _pending.Add(new Packet(data.AsSpan().ToArray(), mode, due, ++_order));
            }

            internal void Deliver(double now, Action<ArraySegment<byte>, DeliveryMode> deliver)
            {
                _pending.Sort((left, right) =>
                {
                    int order = left.Due.CompareTo(right.Due);
                    return order == 0 ? left.Order.CompareTo(right.Order) : order;
                });

                int count = _pending.FindIndex(packet => packet.Due > now);
                if (count == -1) count = _pending.Count;
                if (count == 0) return;

                Packet[] ready = _pending.GetRange(0, count).ToArray();
                _pending.RemoveRange(0, count);
                foreach (Packet packet in ready) deliver(new ArraySegment<byte>(packet.Data), packet.Mode);
            }

            internal void Clear()
            {
                _pending.Clear();
                _reliableDue = 0;
            }
        }

        /// <summary>记录待交付的数据、时刻和发送顺序。</summary>
        private readonly struct Packet
        {
            internal readonly byte[] Data;
            internal readonly DeliveryMode Mode;
            internal readonly double Due;
            internal readonly long Order;

            internal Packet(byte[] data, DeliveryMode mode, double due, long order)
            {
                Data = data;
                Mode = mode;
                Due = due;
                Order = order;
            }
        }
    }
}
