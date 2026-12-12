using System;
using System.Collections.Generic;
using System.Linq;
using LiteFramework.Network.Contracts;
using NUnit.Framework;

namespace LiteFramework.Network.Custom.Tests
{
    /// <summary>验证标准 AES-GCM 向量、双向认证及数据防重放。</summary>
    public sealed class SecureEnvelopeTests
    {
        [TestCase("", "", "", "", "58e2fccefa7e3061367f1d57a4e7455a")]
        [TestCase("00000000000000000000000000000000", "", "0388dace60b6a392f328c2b971b2fe78", "", "ab6e47d42cec13bdf53a67b21257bddf")]
        [TestCase("d9313225f88406e5a55909c5aff5269a86a7a9531534f7da2e4c303d8a318a721c3c0c95956809532fcf0e2449a6b525b16aedf5aa0de657ba637b39",
            "feedfacedeadbeeffeedfacedeadbeefabaddad2",
            "42831ec2217774244b7221b784d0d49ce3aa212f2c02a4e035c17e2329aca12e21d514b25466931c7d8f6a5aac84aa051ba30b396a0aac973d58e091",
            "feffe9928665731c6d6a8f9467308308", "5bc94fbc3221a5db94fae95ae7121a47")]
        public void ManagedCipherMatchesStandardVectors(string sourceHex, string aadHex, string cipherHex, string keyHex, string tagHex)
        {
            byte[] source = Hex(sourceHex);
            byte[] aad = Hex(aadHex);
            byte[] key = keyHex.Length == 0 ? new byte[16] : Hex(keyHex);
            byte[] nonce = keyHex.Length == 0 ? new byte[12] : Hex("cafebabefacedbaddecaf888");
            using var cipher = new ManagedAesGcmCipher(key);
            var encrypted = new byte[source.Length];
            var tag = new byte[16];
            cipher.Encrypt(nonce, source, encrypted, tag, aad);
            Assert.That(encrypted, Is.EqualTo(Hex(cipherHex)));
            Assert.That(tag, Is.EqualTo(Hex(tagHex)));
            var plaintext = new byte[source.Length];
            Assert.That(cipher.TryDecrypt(nonce, encrypted, tag, plaintext, aad), Is.True);
            Assert.That(plaintext, Is.EqualTo(source));
            tag[0] ^= 1;
            Array.Fill(plaintext, (byte)0xfe);
            Assert.That(cipher.TryDecrypt(nonce, encrypted, tag, plaintext, aad), Is.False);
            Assert.That(plaintext.All(value => value == 0xfe), Is.True);
        }

        [Test]
        public void RejectsWrongKeysBeforePublishingServerConnection()
        {
            using var pair = new InMemoryNetworkPair();
            using var client = new SecureEnvelopeClientTransport(pair.Client, new SecureEnvelopeOptions(new byte[16]));
            using var server = new SecureEnvelopeServerTransport(pair.Server,
                new SecureEnvelopeOptions(Enumerable.Repeat((byte)1, 16).ToArray()));
            int errors = 0;
            int connected = 0;
            bool disconnected = false;
            server.OnConnected += _ => connected++;
            server.OnError += (_, __) => errors++;
            client.OnDisconnected += () => disconnected = true;
            server.Start(0);
            client.Connect("localhost", server.BoundPort);
            Pump(client, server);
            Assert.That(disconnected, Is.True);
            Assert.That(client.Connected, Is.False);
            Assert.That(connected, Is.Zero);
            Assert.That(errors, Is.EqualTo(1));
            Assert.Throws<ArgumentException>(() => new SecureEnvelopeOptions(new byte[15]));
        }

        [Test]
        public void EnvelopeAuthenticatesBytesAndRejectsReplayInBothDirections()
        {
            using var pair = new InMemoryNetworkPair();
            var options = new SecureEnvelopeOptions(new byte[32]);
            using var wire = new InterceptingClientTransport(pair.Client);
            using var client = new SecureEnvelopeClientTransport(wire, options);
            using var server = new SecureEnvelopeServerTransport(pair.Server, options);
            int connectionId = 0;
            server.OnConnected += id => connectionId = id;
            server.Start(0);
            client.Connect("localhost", server.BoundPort);
            Pump(client, server);
            Assert.That(client.Connected, Is.True);
            Assert.That(connectionId, Is.Not.Zero);

            var received = new List<byte>();
            var echoed = new List<byte>();
            int clientErrors = 0;
            int serverErrors = 0;
            server.OnError += (_, __) => serverErrors++;
            client.OnError += _ => clientErrors++;
            server.OnData += (id, data, mode) =>
            {
                received.Add(data.Array[data.Offset]);
                server.SendTo(id, data, mode);
            };
            client.OnData += (data, _) => echoed.Add(data.Array[data.Offset]);

            wire.HoldOutgoing = true;
            client.Send(Bytes(27), DeliveryMode.Unreliable);
            byte[] valid = wire.Outgoing;
            byte[] corrupted = (byte[])valid.Clone();
            corrupted[corrupted.Length - 1] ^= 0x80;
            wire.InjectOutgoing(corrupted, DeliveryMode.Unreliable);
            Pump(client, server);
            Assert.That(received, Is.Empty);
            Assert.That(serverErrors, Is.EqualTo(1));

            wire.InjectOutgoing(valid, DeliveryMode.Unreliable);
            Pump(client, server);
            Assert.That(received, Is.EqualTo(new byte[] { 27 }));
            Assert.That(echoed, Is.EqualTo(new byte[] { 27 }));

            wire.InjectOutgoing(valid, DeliveryMode.Unreliable);
            wire.InjectIncoming(wire.Incoming, DeliveryMode.Unreliable);
            Pump(client, server);
            Assert.That(received, Has.Count.EqualTo(1));
            Assert.That(echoed, Has.Count.EqualTo(1));
            Assert.That(serverErrors, Is.EqualTo(2));
            Assert.That(clientErrors, Is.EqualTo(1));

            byte[] priorConnection = valid;
            client.Disconnect();
            wire.HoldOutgoing = false;
            client.Connect("localhost", server.BoundPort);
            Pump(client, server);
            Assert.That(client.Connected, Is.True);
            wire.InjectOutgoing(priorConnection, DeliveryMode.Unreliable);
            Pump(client, server);
            Assert.That(received, Has.Count.EqualTo(1));
            Assert.That(serverErrors, Is.EqualTo(3));
            client.Send(Bytes(42), DeliveryMode.ReliableOrdered);
            Pump(client, server);
            Assert.That(echoed, Is.EqualTo(new byte[] { 27, 42 }));
        }

        [Test]
        public void ReplayWindowAcceptsUnseenOutOfOrderPacketsAndRejectsStalePackets()
        {
            using var pair = new InMemoryNetworkPair();
            var options = new SecureEnvelopeOptions(new byte[32]);
            using var wire = new InterceptingClientTransport(pair.Client);
            using var client = new SecureEnvelopeClientTransport(wire, options);
            using var server = new SecureEnvelopeServerTransport(pair.Server, options);
            server.Start(0);
            client.Connect("localhost", server.BoundPort);
            Pump(client, server);

            var received = new List<byte>();
            int errors = 0;
            server.OnData += (_, data, __) => received.Add(data.Array[data.Offset]);
            server.OnError += (_, __) => errors++;
            wire.HoldOutgoing = true;
            client.Send(Bytes(99), DeliveryMode.ReliableOrdered);
            byte[] delayedReliable = wire.Outgoing;
            var packets = new List<byte[]>();
            for (byte value = 0; value < 66; value++)
            {
                client.Send(Bytes(value), DeliveryMode.Unreliable);
                packets.Add(wire.Outgoing);
            }

            foreach (int i in new[] { 65, 63, 0, 63, 64 })
                wire.InjectOutgoing(packets[i], DeliveryMode.Unreliable);
            Pump(client, server);
            wire.InjectOutgoing(delayedReliable, DeliveryMode.ReliableOrdered);
            Pump(client, server);
            Assert.That(received, Is.EqualTo(new byte[] { 65, 63, 64, 99 }));
            Assert.That(errors, Is.EqualTo(2));
        }

        private static ArraySegment<byte> Bytes(byte value) => new ArraySegment<byte>(new[] { value });

        private static byte[] Hex(string value) => Enumerable.Range(0, value.Length / 2)
            .Select(i => Convert.ToByte(value.Substring(i * 2, 2), 16)).ToArray();

        private static void Pump(INetworkClientTransport client, INetworkServerTransport server)
        {
            for (int i = 0; i < 6; i++)
            {
                client.TickIncoming();
                server.TickIncoming();
                client.TickOutgoing();
                server.TickOutgoing();
            }
        }

        /// <summary>捕获内存链路上的包，以验证收发两端的认证行为。</summary>
        private sealed class InterceptingClientTransport : INetworkClientTransport
        {
            private readonly INetworkClientTransport _inner;
            private bool _disposed;
            public byte[] Outgoing { get; private set; }
            public byte[] Incoming { get; private set; }
            public bool HoldOutgoing { get; set; }
            public bool Connected => _inner.Connected;
            public event Action OnConnected { add => _inner.OnConnected += value; remove => _inner.OnConnected -= value; }
            public event Action OnDisconnected { add => _inner.OnDisconnected += value; remove => _inner.OnDisconnected -= value; }
            public event Action<string> OnError { add => _inner.OnError += value; remove => _inner.OnError -= value; }
            public event Action<ArraySegment<byte>, DeliveryMode> OnData;

            public InterceptingClientTransport(INetworkClientTransport inner)
            {
                _inner = inner;
                _inner.OnData += Receive;
            }

            public void Connect(string host, int port) => _inner.Connect(host, port);
            public void Disconnect() => _inner.Disconnect();
            public void TickIncoming() => _inner.TickIncoming();
            public void TickOutgoing() => _inner.TickOutgoing();

            public void Send(ArraySegment<byte> data, DeliveryMode mode)
            {
                Outgoing = data.AsSpan().ToArray();
                if (!HoldOutgoing) _inner.Send(data, mode);
            }

            public void InjectOutgoing(byte[] data, DeliveryMode mode) => _inner.Send(new ArraySegment<byte>(data), mode);
            public void InjectIncoming(byte[] data, DeliveryMode mode) => OnData?.Invoke(new ArraySegment<byte>(data), mode);

            private void Receive(ArraySegment<byte> data, DeliveryMode mode)
            {
                Incoming = data.AsSpan().ToArray();
                OnData?.Invoke(data, mode);
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                _inner.OnData -= Receive;
                _inner.Dispose();
            }
        }
    }
}
