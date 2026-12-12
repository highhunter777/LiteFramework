using System;

namespace LiteFramework.Network.Custom
{
    /// <summary>配置安全信封的预共享密钥、负载上限和认证时限。</summary>
    public sealed class SecureEnvelopeOptions
    {
        private readonly byte[] _key;

        public SecureEnvelopeOptions(byte[] key, int maxPayloadBytes = 64 * 1024, TimeSpan? handshakeTimeout = null)
        {
            ManagedAesGcmCipher.ValidateKey(key);
            if (maxPayloadBytes <= 0 || maxPayloadBytes > int.MaxValue - SecureEnvelopeProtocol.DataOverhead)
                throw new ArgumentOutOfRangeException(nameof(maxPayloadBytes));
            HandshakeTimeout = handshakeTimeout ?? TimeSpan.FromSeconds(5);
            if (HandshakeTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(handshakeTimeout));
            _key = (byte[])key.Clone();
            MaxPayloadBytes = maxPayloadBytes;
        }

        public int MaxPayloadBytes { get; }
        public TimeSpan HandshakeTimeout { get; }
        internal byte[] CopyKey() => (byte[])_key.Clone();
    }
}
