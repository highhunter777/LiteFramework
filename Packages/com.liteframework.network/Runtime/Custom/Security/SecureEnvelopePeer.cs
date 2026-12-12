using System;
using System.Diagnostics;
using System.Security.Cryptography;
using LiteFramework.Network.Contracts;

namespace LiteFramework.Network.Custom
{
    /// <summary>保留单条连接的认证时限、方向密钥和滑动防重放窗口。</summary>
    internal sealed class SecureEnvelopePeer : IDisposable
    {
        private const int WindowSize = 64;
        private readonly Stopwatch _handshake = Stopwatch.StartNew();
        private readonly SecureEnvelopeOptions _options;
        private readonly Channel _reliable = new Channel();
        private readonly Channel _unreliable = new Channel();
        private IAesGcmCipher _send;
        private IAesGcmCipher _receive;

        internal SecureEnvelopePeer(SecureEnvelopeOptions options) => _options = options;

        internal byte[] ClientChallenge { get; set; }
        internal byte[] ServerChallenge { get; set; }
        internal bool Connected => _send != null;
        internal bool Expired => !Connected && _handshake.Elapsed >= _options.HandshakeTimeout;

        internal void Establish(byte[] key, bool client)
        {
            _send = CreateCipher(key, client);
            try { _receive = CreateCipher(key, !client); }
            catch { Dispose(); throw; }
            _handshake.Stop();
        }

        internal ArraySegment<byte> Encrypt(ArraySegment<byte> payload, DeliveryMode mode)
        {
            if (payload.Count > _options.MaxPayloadBytes) throw new ArgumentOutOfRangeException(nameof(payload));
            Channel channel = GetChannel(mode);
            return new ArraySegment<byte>(SecureEnvelopeProtocol.Encrypt(_send, channel.TakeSequence(), payload, mode));
        }

        internal bool TryDecrypt(ArraySegment<byte> packet, DeliveryMode mode, out ArraySegment<byte> payload, out string error)
        {
            payload = default;
            if (!SecureEnvelopeProtocol.TryReadSequence(packet, mode, _options.MaxPayloadBytes, out ulong sequence))
            {
                error = "安全信封格式无效。";
                return false;
            }

            Channel channel = GetChannel(mode);
            if (!channel.CanAccept(sequence))
            {
                error = "安全信封序号已接收或超出防重放窗口。";
                return false;
            }

            if (!SecureEnvelopeProtocol.TryDecrypt(_receive, sequence, mode, packet, out byte[] bytes))
            {
                error = "安全信封认证失败。";
                return false;
            }

            channel.Accept(sequence);
            payload = new ArraySegment<byte>(bytes);
            error = null;
            return true;
        }

        private Channel GetChannel(DeliveryMode mode) =>
            mode == DeliveryMode.ReliableOrdered ? _reliable : _unreliable;

        /// <summary>分别记录各交付通道的发送序号与接收窗口。</summary>
        private sealed class Channel
        {
            private ulong _next = 1;
            private ulong _highest;
            private ulong _window;

            internal ulong TakeSequence()
            {
                if (_next > SecureEnvelopeProtocol.MaxSequence)
                    throw new InvalidOperationException("安全信封的发送序号已耗尽。");
                return _next++;
            }

            internal bool CanAccept(ulong sequence)
            {
                if (sequence > _highest) return true;
                ulong distance = _highest - sequence;
                return distance < WindowSize && (_window & (1UL << (int)distance)) == 0;
            }

            internal void Accept(ulong sequence)
            {
                if (sequence > _highest)
                {
                    ulong advance = sequence - _highest;
                    _window = advance >= WindowSize ? 1UL : (_window << (int)advance) | 1UL;
                    _highest = sequence;
                }
                else _window |= 1UL << (int)(_highest - sequence);
            }
        }

        private IAesGcmCipher CreateCipher(byte[] key, bool fromClient)
        {
            byte[] derived = SecureEnvelopeProtocol.DeriveKey(key, ClientChallenge, ServerChallenge, fromClient);
            try { return new ManagedAesGcmCipher(derived); }
            finally { CryptographicOperations.ZeroMemory(derived); }
        }

        public void Dispose()
        {
            _send?.Dispose();
            _receive?.Dispose();
            _send = null;
            _receive = null;
        }
    }
}
