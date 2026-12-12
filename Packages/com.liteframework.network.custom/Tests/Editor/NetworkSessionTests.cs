using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Network.Contracts;
using NUnit.Framework;

namespace LiteFramework.Network.Custom.Tests
{
    /// <summary>验证客户端会话的分发、心跳、超时和质量采样。</summary>
    public sealed class NetworkSessionTests
    {
        [Test]
        public void HeartbeatsKeepConnectionAliveAndDispatcherRoutesMessages()
        {
            using var pair = new InMemoryNetworkPair(new InMemoryNetworkOptions
            {
                ClientToServer = new InMemoryNetworkOptions.Link { Latency = TimeSpan.FromMilliseconds(20) },
                ServerToClient = new InMemoryNetworkOptions.Link { Latency = TimeSpan.FromMilliseconds(20) }
            });
            var dispatcher = new NetworkDispatcher();
            using var session = new CustomNetworkSession(pair.Client, Options(), dispatcher);
            var routed = new List<byte>();
            dispatcher.Register(24, payload => routed.Add(payload.Array[payload.Offset]));
            Assert.Throws<ArgumentException>(() => dispatcher.Register(24, _ => { }));
            int id = 0;
            pair.Server.OnConnected += connected => id = connected;
            pair.Server.OnData += (sender, packet, mode) =>
            {
                if (NetworkPacketFramer.TryCreateControlReply(packet, out var reply))
                    pair.Server.SendTo(sender, reply, mode);
                else
                    pair.Server.SendTo(sender, packet, mode);
            };
            pair.Server.Start(0);
            Task connect = session.ConnectAsync(new NetworkEndpoint("localhost", pair.Server.BoundPort));
            Step(pair, session, 10);
            Assert.That(connect.IsCompletedSuccessfully, Is.True);

            session.Send(24, new ArraySegment<byte>(new byte[] { 7 }), DeliveryMode.ReliableOrdered);
            Step(pair, session, 10, 70);
            Assert.That(id, Is.Positive);
            Assert.That(session.State, Is.EqualTo(ConnectionState.Connected));
            Assert.That(routed, Is.EqualTo(new byte[] { 7 }));
            Assert.That(session.CurrentQuality.RttMs, Is.EqualTo(40));
            Assert.That(session.CurrentQuality.LossPermille, Is.Zero);
            Assert.That(dispatcher.Unregister(24), Is.True);
            Assert.That(dispatcher.Dispatch(24, default), Is.False);
        }

        [Test]
        public void RecordsProbeLossThenDisconnectsWhenServerStopsResponding()
        {
            using var pair = new InMemoryNetworkPair();
            var options = Options();
            options.AutoReconnect = false;
            using var session = new CustomNetworkSession(pair.Client, options);
            bool respond = true;
            pair.Server.OnData += (id, packet, mode) =>
            {
                if (respond && NetworkPacketFramer.TryRead(packet, out var kind, out _, out _) &&
                    kind == NetworkPacketFramer.FrameKind.Ping &&
                    NetworkPacketFramer.TryCreateControlReply(packet, out var reply))
                    pair.Server.SendTo(id, reply, mode);
            };
            pair.Server.Start(0);
            session.ConnectAsync(new NetworkEndpoint("localhost", pair.Server.BoundPort));
            Step(pair, session, 10, 40);
            Assert.That(session.State, Is.EqualTo(ConnectionState.Connected));
            Assert.That(session.CurrentQuality.LossPermille, Is.EqualTo(1000));
            Assert.That(session.CurrentQuality.RttMs, Is.EqualTo(-1));

            respond = false;
            Step(pair, session, 10, 40);
            Assert.That(session.State, Is.EqualTo(ConnectionState.Disconnected));
            Assert.That(session.CurrentQuality, Is.EqualTo(default(NetworkQualitySnapshot)));
            Assert.That(pair.Client.Connected, Is.False);
        }

        [Test]
        public void FailedRetriesDoubleTheirDelayUntilConnectionSucceeds()
        {
            using var pair = new InMemoryNetworkPair();
            using var session = new CustomNetworkSession(pair.Client, Options());
            var attempts = new List<double>();
            double time = 0;
            pair.Client.OnError += _ => attempts.Add(time);
            const int port = 9012;
            Task connect = session.ConnectAsync(new NetworkEndpoint("localhost", port));
            Assert.That(session.State, Is.EqualTo(ConnectionState.Reconnecting));

            for (int i = 0; i < 9; i++)
            {
                time += 10;
                Step(pair, session, 10);
            }
            Assert.That(attempts, Is.EqualTo(new double[] { 0, 30, 90 }));
            pair.Server.Start(port);
            Step(pair, session, 10, 8);
            Assert.That(connect.IsCompleted, Is.False);
            Step(pair, session, 10, 2);
            Assert.That(connect.IsCompletedSuccessfully, Is.True);
            Assert.That(session.State, Is.EqualTo(ConnectionState.Connected));

            pair.InjectDisconnect();
            Assert.That(session.State, Is.EqualTo(ConnectionState.Reconnecting));
            Step(pair, session, 10, 4);
            Assert.That(session.State, Is.EqualTo(ConnectionState.Connected));
            Assert.That(session.DisconnectAsync().IsCompletedSuccessfully, Is.True);
            Step(pair, session, 10, 10);
            Assert.That(session.State, Is.EqualTo(ConnectionState.Disconnected));
        }

        [Test]
        public void CancellingPendingConnectionStopsItOnNextTick()
        {
            using var pair = new InMemoryNetworkPair();
            using var session = new CustomNetworkSession(pair.Client, Options());
            using var cancellation = new CancellationTokenSource();
            pair.Server.Start(0);
            Task connect = session.ConnectAsync(new NetworkEndpoint("localhost", pair.Server.BoundPort), cancellation.Token);
            cancellation.Cancel();
            Step(pair, session, 10);
            Assert.That(connect.IsCanceled, Is.True);
            Assert.That(session.State, Is.EqualTo(ConnectionState.Disconnected));
            Assert.That(pair.Client.Connected, Is.False);
        }

        [Test]
        public void QualityProbeTracksRollingLossAndIgnoresDuplicateReplies()
        {
            var probe = new NetworkQualityProbe(2);
            probe.RecordSent(1, 10);
            probe.RecordSent(2, 20);
            Assert.That(probe.RecordReply(1, 45), Is.True);
            Assert.That(probe.RecordReply(1, 46), Is.False);
            probe.Expire(80, 60);
            Assert.That(probe.Snapshot(true), Is.EqualTo(new NetworkQualitySnapshot(35, 500, true)));
            probe.RecordSent(3, 85);
            Assert.That(probe.RecordReply(3, 110), Is.True);
            Assert.That(probe.Snapshot(true), Is.EqualTo(new NetworkQualitySnapshot(25, 500, true)));
            probe.RecordSent(4, 120);
            Assert.That(probe.RecordReply(4, 140), Is.True);
            Assert.That(probe.Snapshot(true).LossPermille, Is.Zero);
        }

        [Test]
        public void FramerHandlesOffsetEmptyPayloadAndInvalidFrames()
        {
            var framed = NetworkPacketFramer.WriteMessage(7, default);
            var padded = new byte[framed.Count + 3];
            framed.AsSpan().CopyTo(padded.AsSpan(3));
            Assert.That(NetworkPacketFramer.TryRead(new ArraySegment<byte>(padded, 3, framed.Count),
                out var kind, out int id, out var payload), Is.True);
            Assert.That(kind, Is.EqualTo(NetworkPacketFramer.FrameKind.Message));
            Assert.That(id, Is.EqualTo(7));
            Assert.That(payload.Count, Is.Zero);
            padded[3] = 0;
            Assert.That(NetworkPacketFramer.TryRead(new ArraySegment<byte>(padded, 3, framed.Count),
                out _, out _, out _), Is.False);
            Assert.That(NetworkPacketFramer.TryRead(default, out _, out _, out _), Is.False);
        }

        private static CustomNetworkSessionOptions Options() => new CustomNetworkSessionOptions
        {
            HeartbeatInterval = TimeSpan.FromMilliseconds(50),
            IdleTimeout = TimeSpan.FromMilliseconds(250),
            ProbeInterval = TimeSpan.FromMilliseconds(60),
            ProbeTimeout = TimeSpan.FromMilliseconds(100),
            InitialReconnectDelay = TimeSpan.FromMilliseconds(30),
            MaxReconnectDelay = TimeSpan.FromMilliseconds(90)
        };

        private static void Step(InMemoryNetworkPair pair, CustomNetworkSession session, int ms, int count = 1)
        {
            for (int i = 0; i < count; i++)
            {
                pair.AdvanceTime(TimeSpan.FromMilliseconds(ms));
                pair.Server.TickIncoming();
                session.Tick(ms * 0.001000001f);
                pair.Server.TickOutgoing();
            }
        }
    }
}
