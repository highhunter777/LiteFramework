using System;
using System.Collections.Generic;
using LiteFramework.Network.Contracts;
using NUnit.Framework;

namespace LiteFramework.Network.Custom.Tests
{
    /// <summary>验证内存网络方向、可靠性和可复现的弱网条件。</summary>
    public sealed class InMemoryNetworkTests
    {
        [Test]
        public void DelaysCopiesAndDropsOnlyUnreliableTraffic()
        {
            using var pair = new InMemoryNetworkPair(new InMemoryNetworkOptions
            {
                ClientToServer = new InMemoryNetworkOptions.Link
                {
                    Latency = TimeSpan.FromMilliseconds(25),
                    PacketLossRate = 1
                }
            });
            int id = Connect(pair);
            var received = new List<byte>();
            pair.Server.OnData += (sender, data, _) =>
            {
                Assert.That(sender, Is.EqualTo(id));
                received.Add(data.Array[data.Offset]);
            };
            byte[] bytes = { 9, 1, 8 };
            pair.Client.Send(new ArraySegment<byte>(bytes, 1, 1), DeliveryMode.ReliableOrdered);
            bytes[1] = 2;
            pair.Client.Send(new ArraySegment<byte>(bytes, 1, 1), DeliveryMode.Unreliable);
            bytes[1] = 3;
            pair.Client.Send(new ArraySegment<byte>(bytes, 1, 1), DeliveryMode.ReliableOrdered);

            var echoed = new List<byte>();
            pair.Client.OnData += (data, _) => echoed.Add(data.Array[data.Offset]);
            pair.Server.Broadcast(new ArraySegment<byte>(bytes, 1, 1), DeliveryMode.Unreliable);
            pair.Client.TickIncoming();
            Assert.That(echoed, Is.EqualTo(new byte[] { 3 }));

            pair.AdvanceTime(TimeSpan.FromMilliseconds(24));
            pair.Server.TickIncoming();
            Assert.That(received, Is.Empty);
            pair.AdvanceTime(TimeSpan.FromMilliseconds(1));
            pair.Server.TickIncoming();
            Assert.That(received, Is.EqualTo(new byte[] { 1, 3 }));

            pair.Client.Send(new ArraySegment<byte>(bytes, 1, 1), DeliveryMode.ReliableOrdered);
            pair.InjectDisconnect();
            Assert.That(pair.Client.Connected, Is.False);
            Assert.That(pair.Server.GetRemoteAddress(id), Is.Empty);
            Assert.That(Connect(pair, start: false), Is.Not.EqualTo(id));
            pair.AdvanceTime(TimeSpan.FromSeconds(1));
            pair.Server.TickIncoming();
            Assert.That(received, Is.EqualTo(new byte[] { 1, 3 }));
        }

        [Test]
        public void RandomSeedReproducesLossAndReordering()
        {
            List<int> first = RunWeakLink(31);
            Assert.That(RunWeakLink(31), Is.EqualTo(first));
            Assert.That(RunWeakLink(13), Is.Not.EqualTo(first));
            Assert.That(first.Count, Is.InRange(1, 127));
            Assert.That(first, Is.Not.Ordered);
        }

        private static List<int> RunWeakLink(int seed)
        {
            using var pair = new InMemoryNetworkPair(new InMemoryNetworkOptions
            {
                Seed = seed,
                ClientToServer = new InMemoryNetworkOptions.Link
                {
                    Latency = TimeSpan.FromMilliseconds(20),
                    Jitter = TimeSpan.FromMilliseconds(10),
                    PacketLossRate = 0.25,
                    ReorderRate = 0.5
                }
            });
            Connect(pair);
            var received = new List<int>();
            pair.Server.OnData += (_, data, __) => received.Add(data.Array[data.Offset]);
            for (int i = 0; i < 128; i++)
                pair.Client.Send(new ArraySegment<byte>(new[] { (byte)i }), DeliveryMode.Unreliable);
            pair.AdvanceTime(TimeSpan.FromSeconds(1));
            pair.Server.TickIncoming();
            return received;
        }

        private static int Connect(InMemoryNetworkPair pair, bool start = true)
        {
            if (start) pair.Server.Start(0);
            int id = 0;
            void Record(int value) => id = value;
            pair.Server.OnConnected += Record;
            pair.Client.Connect("localhost", pair.Server.BoundPort);
            pair.Client.TickIncoming();
            pair.Server.OnConnected -= Record;
            Assert.That(pair.Client.Connected, Is.True);
            Assert.That(pair.Server.GetRemoteAddress(id), Is.EqualTo("127.0.0.1"));
            return id;
        }
    }
}
