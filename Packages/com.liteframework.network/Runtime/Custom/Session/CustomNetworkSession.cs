using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Network.Contracts;
using FrameKind = LiteFramework.Network.Custom.NetworkPacketFramer.FrameKind;

namespace LiteFramework.Network.Custom
{
    /// <summary>逐帧管理客户端连接、业务分发、心跳与质量探测，并拥有传入的传输。</summary>
    public sealed class CustomNetworkSession : INetworkSession, INetworkQualityMonitor
    {
        private readonly INetworkClientTransport _transport;
        private readonly INetworkDispatcher _dispatcher;
        private readonly CustomNetworkSessionOptions _options;
        private readonly NetworkQualityProbe _probe;
        private TaskCompletionSource<bool> _connection;
        private CancellationToken _connectionCancellation;
        private NetworkEndpoint _endpoint;
        private ConnectionState _state;
        private NetworkQualitySnapshot _quality;
        private double _now;
        private double _retryAt;
        private double _retryDelay;
        private double _attemptDeadline;
        private double _lastReceived;
        private double _nextHeartbeat;
        private double _nextProbe;
        private int _nextSequence;
        private bool _attempting;
        private bool _disposed;

        public CustomNetworkSession(INetworkClientTransport transport, CustomNetworkSessionOptions options = null,
            INetworkDispatcher dispatcher = null)
        {
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _options = (options ?? new CustomNetworkSessionOptions()).Snapshot();
            _dispatcher = dispatcher;
            _probe = new NetworkQualityProbe(_options.ProbeWindowSize);
            _transport.OnConnected += HandleConnected;
            _transport.OnDisconnected += HandleDisconnected;
            _transport.OnData += HandleData;
            _transport.OnError += HandleError;
        }

        public ConnectionState State { get { ThrowIfDisposed(); return _state; } }
        public NetworkQualitySnapshot CurrentQuality { get { ThrowIfDisposed(); return _quality; } }
        public event Action<ConnectionState> StateChanged;
        public event Action<int, ArraySegment<byte>, DeliveryMode> MessageReceived;
        public event Action<NetworkQualitySnapshot> QualityUpdated;
        public event Action<string> OnError;

        public Task ConnectAsync(NetworkEndpoint endpoint, CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            if (cancellationToken.IsCancellationRequested) return Task.FromCanceled(cancellationToken);
            if (_state != ConnectionState.Disconnected) throw new InvalidOperationException("会话已有连接流程。");
            if (endpoint.Host == null) throw new ArgumentException("会话需要有效的目标端点。", nameof(endpoint));

            _endpoint = endpoint;
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _connection = completion;
            _connectionCancellation = cancellationToken;
            _retryDelay = _options.InitialReconnectDelay.TotalMilliseconds;
            SetState(ConnectionState.Connecting);
            if (ReferenceEquals(_connection, completion) && _state == ConnectionState.Connecting) BeginAttempt();
            return completion.Task;
        }

        public Task DisconnectAsync(CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            if (cancellationToken.IsCancellationRequested) return Task.FromCanceled(cancellationToken);
            if (_state != ConnectionState.Disconnected)
            {
                TakeConnection()?.TrySetCanceled();
                StopConnection();
            }
            return Task.CompletedTask;
        }

        public void Send(int messageId, ArraySegment<byte> payload, DeliveryMode mode)
        {
            ThrowIfDisposed();
            TransportArguments.ValidateDelivery(mode);
            if (_state != ConnectionState.Connected) throw new InvalidOperationException("会话尚未连接。");
            _transport.Send(NetworkPacketFramer.WriteMessage(messageId, payload), mode);
        }

        public void Tick(float deltaTime)
        {
            ThrowIfDisposed();
            if (!(deltaTime >= 0) || float.IsInfinity(deltaTime))
                throw new ArgumentOutOfRangeException(nameof(deltaTime));

            _now += deltaTime * 1000.0;
            if (CancelIfRequested() || _state == ConnectionState.Disconnected) return;

            _transport.TickIncoming();
            if (_disposed || CancelIfRequested() || _state == ConnectionState.Disconnected) return;

            if (_attempting && _now >= _attemptDeadline)
                FailAttempt(new TimeoutException("连接尝试超时。"), closeTransport: true);
            else if (_state == ConnectionState.Connected)
                TickConnected();
            else if (_state == ConnectionState.Reconnecting && !_attempting && _now >= _retryAt)
                BeginAttempt();

            if (!_disposed && _state != ConnectionState.Disconnected) _transport.TickOutgoing();
        }

        private void BeginAttempt()
        {
            if (CancelIfRequested()) return;
            _attempting = true;
            _attemptDeadline = _now + _options.ConnectTimeout.TotalMilliseconds;
            _transport.Connect(_endpoint.Host, _endpoint.Port);
        }

        private void TickConnected()
        {
            if (_now - _lastReceived >= _options.IdleTimeout.TotalMilliseconds)
            {
                FailAttempt(new TimeoutException("会话心跳超时。"), closeTransport: true);
                return;
            }

            _probe.Expire(_now, _options.ProbeTimeout.TotalMilliseconds);
            PublishQuality();
            if (_state != ConnectionState.Connected) return;
            if (_now >= _nextHeartbeat)
            {
                _nextHeartbeat = _now + _options.HeartbeatInterval.TotalMilliseconds;
                SendControl(FrameKind.Ping, 0, DeliveryMode.Unreliable);
            }
            if (_state == ConnectionState.Connected && _now >= _nextProbe)
            {
                _nextProbe = _now + _options.ProbeInterval.TotalMilliseconds;
                int sequence = _nextSequence;
                _nextSequence = sequence == int.MaxValue ? 0 : sequence + 1;
                _probe.RecordSent(sequence, _now);
                SendControl(FrameKind.Probe, sequence, DeliveryMode.Unreliable);
            }
        }

        private void HandleConnected()
        {
            if (!_attempting || CancelIfRequested()) return;
            _attempting = false;
            _lastReceived = _now;
            _nextHeartbeat = _now + _options.HeartbeatInterval.TotalMilliseconds;
            _nextProbe = _now + _options.ProbeInterval.TotalMilliseconds;
            _retryDelay = _options.InitialReconnectDelay.TotalMilliseconds;
            TakeConnection()?.TrySetResult(true);
            SetState(ConnectionState.Connected);
        }

        private void HandleDisconnected()
        {
            if (_attempting || _state == ConnectionState.Connected)
                FailAttempt(new IOException("联机传输已断开。"), closeTransport: false);
        }

        private void HandleError(string message) => OnError?.Invoke(message);

        private void HandleData(ArraySegment<byte> data, DeliveryMode mode)
        {
            if (_state != ConnectionState.Connected) return;
            if (!NetworkPacketFramer.TryRead(data, out FrameKind kind, out int id, out ArraySegment<byte> payload))
            {
                HandleError("收到无效的联机会话帧。");
                return;
            }

            _lastReceived = _now;
            switch (kind)
            {
                case FrameKind.Message:
                    _dispatcher?.Dispatch(id, payload);
                    if (_state == ConnectionState.Connected) MessageReceived?.Invoke(id, payload, mode);
                    break;
                case FrameKind.Ping:
                    SendControl(FrameKind.Pong, id, mode);
                    break;
                case FrameKind.Probe:
                    SendControl(FrameKind.ProbeReply, id, mode);
                    break;
                case FrameKind.ProbeReply:
                    _probe.Expire(_now, _options.ProbeTimeout.TotalMilliseconds);
                    _probe.RecordReply(id, _now);
                    PublishQuality();
                    break;
            }
        }

        private void SendControl(FrameKind kind, int id, DeliveryMode mode) =>
            _transport.Send(NetworkPacketFramer.WriteControl(kind, id), mode);

        private void FailAttempt(Exception error, bool closeTransport)
        {
            if (CancelIfRequested()) return;
            _attempting = false;
            _probe.Reset();
            if (_options.AutoReconnect)
            {
                _retryAt = _now + _retryDelay;
                _retryDelay = Math.Min(_retryDelay * 2, _options.MaxReconnectDelay.TotalMilliseconds);
                SetState(ConnectionState.Reconnecting, closeTransport);
            }
            else
            {
                TakeConnection()?.TrySetException(error);
                SetState(ConnectionState.Disconnected, closeTransport);
            }
            if (closeTransport && !_disposed) HandleError(error.Message);
        }

        private bool CancelIfRequested()
        {
            if (_connection == null || !_connectionCancellation.IsCancellationRequested) return false;
            CancellationToken token = _connectionCancellation;
            TakeConnection().TrySetCanceled(token);
            StopConnection();
            return true;
        }

        private void StopConnection()
        {
            _attempting = false;
            _probe.Reset();
            SetState(ConnectionState.Disconnected, closeTransport: true);
        }

        private TaskCompletionSource<bool> TakeConnection()
        {
            TaskCompletionSource<bool> completion = _connection;
            _connection = null;
            _connectionCancellation = default;
            return completion;
        }

        private void SetState(ConnectionState state, bool closeTransport = false)
        {
            bool changed = _state != state;
            _state = state;
            if (closeTransport) _transport.Disconnect();
            if (_state != state || _disposed) return;
            if (changed) StateChanged?.Invoke(state);
            PublishQuality();
        }

        private void PublishQuality()
        {
            if (_disposed) return;
            NetworkQualitySnapshot next = _probe.Snapshot(_state == ConnectionState.Connected);
            if (_quality.Equals(next)) return;
            _quality = next;
            QualityUpdated?.Invoke(next);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _state = ConnectionState.Disconnected;
            TakeConnection()?.TrySetException(new ObjectDisposedException(nameof(CustomNetworkSession)));
            _transport.OnConnected -= HandleConnected;
            _transport.OnDisconnected -= HandleDisconnected;
            _transport.OnData -= HandleData;
            _transport.OnError -= HandleError;
            _transport.Dispose();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(CustomNetworkSession));
        }
    }
}
