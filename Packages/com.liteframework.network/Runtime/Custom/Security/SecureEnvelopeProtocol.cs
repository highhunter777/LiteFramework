using System;
using System.Buffers.Binary;
using System.Security.Cryptography;
using LiteFramework.Network.Contracts;

namespace LiteFramework.Network.Custom
{
    /// <summary>定义认证握手、方向密钥派生和数据包编码。</summary>
    internal static class SecureEnvelopeProtocol
    {
        internal const byte Hello = 1;
        internal const byte Challenge = 2;
        internal const byte Finish = 3;
        internal const byte Ready = 4;
        private const byte Data = 5;
        private const byte ClientKey = 6;
        private const byte ServerKey = 7;
        private const byte Version = 1;
        private const int NonceLength = 32;
        private const int AuthLength = 32;
        private const int HandshakeHeader = 2;
        private const int DataHeader = 3 + sizeof(ulong);
        internal const ulong MaxSequence = ulong.MaxValue >> 1;
        internal const int DataOverhead = DataHeader + ManagedAesGcmCipher.TagSize;

        internal static byte[] NewChallenge()
        {
            var challenge = new byte[NonceLength];
            using RandomNumberGenerator random = RandomNumberGenerator.Create();
            random.GetBytes(challenge);
            return challenge;
        }

        internal static byte[] Handshake(byte type, byte[] key, byte[] client, byte[] server = null)
        {
            int headerSize = HandshakeHeader + NonceLength + (server?.Length ?? 0);
            var packet = new byte[headerSize + AuthLength];
            packet[0] = Version;
            packet[1] = type;
            client.CopyTo(packet, HandshakeHeader);
            server?.CopyTo(packet, HandshakeHeader + NonceLength);
            Authenticate(key, packet, headerSize).CopyTo(packet, headerSize);
            return packet;
        }

        internal static bool TryReadHandshake(ArraySegment<byte> packet, DeliveryMode mode, byte type, byte[] key,
            byte[] expectedClient, byte[] expectedServer, out byte[] client, out byte[] server)
        {
            client = null;
            server = null;
            int length = HandshakeHeader + NonceLength * (type == Hello ? 1 : 2);
            ReadOnlySpan<byte> bytes = packet.AsSpan();
            if (mode != DeliveryMode.ReliableOrdered || bytes.Length != length + AuthLength ||
                bytes[0] != Version || bytes[1] != type) return false;

            ReadOnlySpan<byte> clientChallenge = bytes.Slice(HandshakeHeader, NonceLength);
            ReadOnlySpan<byte> serverChallenge = bytes.Slice(HandshakeHeader + NonceLength, length - HandshakeHeader - NonceLength);
            if (expectedClient != null && !CryptographicOperations.FixedTimeEquals(clientChallenge, expectedClient)) return false;
            if (expectedServer != null && !CryptographicOperations.FixedTimeEquals(serverChallenge, expectedServer)) return false;
            using var hmac = new HMACSHA256(key);
            byte[] stamp = hmac.ComputeHash(packet.Array, packet.Offset, length);
            if (!CryptographicOperations.FixedTimeEquals(stamp, bytes.Slice(length))) return false;

            client = clientChallenge.ToArray();
            server = serverChallenge.ToArray();
            return true;
        }

        internal static byte[] DeriveKey(byte[] key, byte[] client, byte[] server, bool fromClient)
        {
            byte[] context = Handshake(fromClient ? ClientKey : ServerKey, key, client, server);
            return context.AsSpan(context.Length - AuthLength).ToArray();
        }

        internal static byte[] Encrypt(IAesGcmCipher cipher, ulong sequence, ArraySegment<byte> payload, DeliveryMode mode)
        {
            var packet = new byte[checked(payload.Count + DataOverhead)];
            packet[0] = Version;
            packet[1] = Data;
            packet[2] = (byte)mode;
            BinaryPrimitives.WriteUInt64BigEndian(packet.AsSpan(3), sequence);
            Span<byte> nonce = stackalloc byte[ManagedAesGcmCipher.NonceSize];
            WriteNonce(nonce, sequence, mode);
            cipher.Encrypt(nonce, payload.AsSpan(), packet.AsSpan(DataHeader, payload.Count),
                packet.AsSpan(DataHeader + payload.Count), packet.AsSpan(0, DataHeader));
            return packet;
        }

        internal static bool TryReadSequence(ArraySegment<byte> packet, DeliveryMode mode, int limit, out ulong sequence)
        {
            sequence = 0;
            ReadOnlySpan<byte> bytes = packet.AsSpan();
            if (bytes.Length < DataOverhead || bytes.Length - DataOverhead > limit ||
                bytes[0] != Version || bytes[1] != Data || bytes[2] != (byte)mode) return false;

            sequence = BinaryPrimitives.ReadUInt64BigEndian(bytes.Slice(3));
            return sequence != 0 && sequence <= MaxSequence;
        }

        internal static bool TryDecrypt(IAesGcmCipher cipher, ulong sequence, DeliveryMode mode,
            ArraySegment<byte> packet, out byte[] payload)
        {
            ReadOnlySpan<byte> bytes = packet.AsSpan();
            int length = bytes.Length - DataOverhead;
            Span<byte> nonce = stackalloc byte[ManagedAesGcmCipher.NonceSize];
            WriteNonce(nonce, sequence, mode);
            var result = new byte[length];
            if (cipher.TryDecrypt(nonce, bytes.Slice(DataHeader, length), bytes.Slice(DataHeader + length),
                result, bytes.Slice(0, DataHeader)))
            {
                payload = result;
                return true;
            }
            payload = null;
            return false;
        }

        private static byte[] Authenticate(byte[] key, byte[] bytes, int length)
        {
            using var hmac = new HMACSHA256(key);
            return hmac.ComputeHash(bytes, 0, length);
        }

        private static void WriteNonce(Span<byte> nonce, ulong sequence, DeliveryMode mode)
        {
            nonce.Clear();
            ulong channel = mode == DeliveryMode.ReliableOrdered ? 0 : 1UL << 63;
            BinaryPrimitives.WriteUInt64BigEndian(nonce.Slice(nonce.Length - sizeof(ulong)), sequence | channel);
        }
    }
}
