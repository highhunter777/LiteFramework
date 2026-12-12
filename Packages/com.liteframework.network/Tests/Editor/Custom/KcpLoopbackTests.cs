using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using LiteFramework.Network.Contracts;
using NUnit.Framework;

namespace LiteFramework.Network.Custom.Tests
{
    /// <summary>通过系统分配的 UDP 端口验证明文及加密 KCP 回环。</summary>
    public sealed class KcpLoopbackTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void DynamicPortSupportsBothChannelsAndCleansUpConnections(bool secure)
        {
            var options = new SecureEnvelopeOptions(new byte[32]);
            using var kcpServer = new KcpServerTransport();
            using var kcpClient = new KcpClientTransport();
            using INetworkServerTransport server = secure ? new SecureEnvelopeServerTransport(kcpServer, options) : kcpServer;
            using INetworkClientTransport client = secure ? new SecureEnvelopeClientTransport(kcpClient, options) : kcpClient;

            var errors = new List<string>();
            kcpServer.OnError += (_, error) => errors.Add(error);
            client.OnError += errors.Add;
            if (server is SecureEnvelopeServerTransport envelope) envelope.OnError += (_, error) => errors.Add(error);
            int? connectionId = null;
            int? disconnectedId = null;
            bool clientDisconnected = false;
            server.OnConnected += id => connectionId = id;
            server.OnDisconnected += id => disconnectedId = id;
            client.OnDisconnected += () => clientDisconnected = true;

            server.Start(0);
            int port = server.BoundPort;
            Assert.That(port, Is.Positive);
            client.Connect("127.0.0.1", port);
            Pump(client, server, () => client.Connected && connectionId.HasValue, errors);
            int id = connectionId.Value;
            Assert.That(server.GetRemoteAddress(id), Is.EqualTo("127.0.0.1"));

            var fromClient = new Dictionary<DeliveryMode, string>();
            var fromServer = new Dictionary<DeliveryMode, string>();
            server.OnData += (remote, data, mode) =>
            {
                Assert.That(remote, Is.EqualTo(id));
                fromClient.Add(mode, Convert.ToBase64String(data.Array, data.Offset, data.Count));
                server.SendTo(remote, data, mode);
            };
            client.OnData += (data, mode) => fromServer.Add(mode, Convert.ToBase64String(data.Array, data.Offset, data.Count));

            RoundTrip(DeliveryMode.ReliableOrdered, new byte[] { 1, 2, 3 });
            RoundTrip(DeliveryMode.Unreliable, new byte[] { 4, 5, 6 });
            client.Disconnect();
            Pump(client, server, () => clientDisconnected && disconnectedId.HasValue, errors);
            Assert.That(disconnectedId, Is.EqualTo(id));
            Assert.That(client.Connected, Is.False);
            Assert.That(server.GetRemoteAddress(id), Is.Empty);
            server.Stop();
            Assert.That(server.BoundPort, Is.Zero);
            server.Start(port);
            Assert.That(server.BoundPort, Is.EqualTo(port));
            server.Stop();

            void RoundTrip(DeliveryMode mode, byte[] payload)
            {
                client.Send(new ArraySegment<byte>(payload), mode);
                Pump(client, server, () => fromServer.ContainsKey(mode), errors);
                Assert.That(fromClient[mode], Is.EqualTo(Convert.ToBase64String(payload)));
                Assert.That(fromServer[mode], Is.EqualTo(fromClient[mode]));
            }
        }

        private static void Pump(INetworkClientTransport client, INetworkServerTransport server,
            Func<bool> ready, List<string> errors)
        {
            var clock = Stopwatch.StartNew();
            while (!ready() && clock.Elapsed < TimeSpan.FromSeconds(4))
            {
                server.TickIncoming();
                client.TickIncoming();
                server.TickOutgoing();
                client.TickOutgoing();
                Assert.That(errors, Is.Empty);
                Thread.Sleep(2);
            }
            Assert.That(ready(), Is.True, "回环状态未在时限内推进。");
        }
    }
}
