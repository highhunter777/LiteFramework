using System;
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace LiteFramework.Network.Custom
{
    /// <summary>通过 AES 块密码实现兼容 Unity Mono 的托管 GCM。</summary>
    public sealed class ManagedAesGcmCipher : IAesGcmCipher
    {
        internal const int NonceSize = 12;
        internal const int TagSize = 16;
        private const int BlockSize = 16;
        private const ulong Reduction = 0xe100000000000000UL;

        private readonly Aes _aes;
        private readonly ICryptoTransform _encryptor;
        private readonly byte[] _input = new byte[BlockSize];
        private readonly byte[] _output = new byte[BlockSize];
        private ulong _hashHigh;
        private ulong _hashLow;
        private bool _disposed;

        public ManagedAesGcmCipher(byte[] key)
        {
            ValidateKey(key);
            _aes = Aes.Create();
            try
            {
                _aes.Mode = CipherMode.ECB;
                _aes.Padding = PaddingMode.None;
                _aes.Key = key;
                _encryptor = _aes.CreateEncryptor();
                EncryptBlock();
                _hashHigh = BinaryPrimitives.ReadUInt64BigEndian(_output);
                _hashLow = BinaryPrimitives.ReadUInt64BigEndian(_output.AsSpan(8));
            }
            catch
            {
                _encryptor?.Dispose();
                _aes.Dispose();
                throw;
            }
        }

        public void Encrypt(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> plaintext, Span<byte> ciphertext,
            Span<byte> tag, ReadOnlySpan<byte> associatedData)
        {
            Validate(nonce, plaintext.Length, ciphertext.Length, tag);
            Transform(nonce, plaintext, ciphertext);
            WriteTag(nonce, associatedData, ciphertext, tag);
        }

        public bool TryDecrypt(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> ciphertext, ReadOnlySpan<byte> tag,
            Span<byte> plaintext, ReadOnlySpan<byte> associatedData)
        {
            Validate(nonce, ciphertext.Length, plaintext.Length, tag);
            Span<byte> expected = stackalloc byte[TagSize];
            WriteTag(nonce, associatedData, ciphertext, expected);
            if (!CryptographicOperations.FixedTimeEquals(expected, tag)) return false;
            Transform(nonce, ciphertext, plaintext);
            return true;
        }

        private void Transform(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> source, Span<byte> destination)
        {
            nonce.CopyTo(_input);
            uint blockNumber = 2;
            while (!source.IsEmpty)
            {
                BinaryPrimitives.WriteUInt32BigEndian(_input.AsSpan(NonceSize), blockNumber++);
                EncryptBlock();
                int bytes = Math.Min(BlockSize, source.Length);
                for (int i = 0; i < bytes; i++) destination[i] = (byte)(source[i] ^ _output[i]);
                source = source.Slice(bytes);
                destination = destination.Slice(bytes);
            }
        }

        private void WriteTag(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> aad, ReadOnlySpan<byte> ciphertext, Span<byte> tag)
        {
            ulong high = 0;
            ulong low = 0;
            Hash(aad, ref high, ref low);
            Hash(ciphertext, ref high, ref low);
            high ^= (ulong)aad.Length * 8;
            low ^= (ulong)ciphertext.Length * 8;
            Multiply(ref high, ref low);

            nonce.CopyTo(_input);
            BinaryPrimitives.WriteUInt32BigEndian(_input.AsSpan(NonceSize), 1);
            EncryptBlock();
            BinaryPrimitives.WriteUInt64BigEndian(tag, high ^ BinaryPrimitives.ReadUInt64BigEndian(_output));
            BinaryPrimitives.WriteUInt64BigEndian(tag.Slice(8), low ^ BinaryPrimitives.ReadUInt64BigEndian(_output.AsSpan(8)));
        }

        private void Hash(ReadOnlySpan<byte> bytes, ref ulong high, ref ulong low)
        {
            while (bytes.Length >= BlockSize)
            {
                high ^= BinaryPrimitives.ReadUInt64BigEndian(bytes);
                low ^= BinaryPrimitives.ReadUInt64BigEndian(bytes.Slice(8));
                Multiply(ref high, ref low);
                bytes = bytes.Slice(BlockSize);
            }
            if (bytes.IsEmpty) return;

            Span<byte> last = stackalloc byte[BlockSize];
            last.Clear();
            bytes.CopyTo(last);
            high ^= BinaryPrimitives.ReadUInt64BigEndian(last);
            low ^= BinaryPrimitives.ReadUInt64BigEndian(last.Slice(8));
            Multiply(ref high, ref low);
        }

        private void Multiply(ref ulong high, ref ulong low)
        {
            ulong resultHigh = 0;
            ulong resultLow = 0;
            ulong factorHigh = _hashHigh;
            ulong factorLow = _hashLow;
            for (int i = 0; i < 128; i++)
            {
                ulong bit = unchecked(0UL - (high >> 63));
                resultHigh ^= factorHigh & bit;
                resultLow ^= factorLow & bit;
                high = (high << 1) | (low >> 63);
                low <<= 1;

                ulong carry = unchecked(0UL - (factorLow & 1UL));
                factorLow = (factorLow >> 1) | (factorHigh << 63);
                factorHigh = (factorHigh >> 1) ^ (Reduction & carry);
            }
            high = resultHigh;
            low = resultLow;
        }

        private void EncryptBlock() => _encryptor.TransformBlock(_input, 0, BlockSize, _output, 0);

        private void Validate(ReadOnlySpan<byte> nonce, int inputLength, int outputLength, ReadOnlySpan<byte> tag)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(ManagedAesGcmCipher));
            if (nonce.Length != NonceSize) throw new ArgumentException("随机数长度必须为 12 字节。", nameof(nonce));
            if (inputLength != outputLength) throw new ArgumentException("输出缓冲区长度必须与输入相同。");
            if (tag.Length != TagSize) throw new ArgumentException("认证标签长度必须为 16 字节。", nameof(tag));
        }

        internal static void ValidateKey(byte[] key)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            if (key.Length != 16 && key.Length != 24 && key.Length != 32)
                throw new ArgumentException("AES 密钥必须为 16、24 或 32 字节。", nameof(key));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _hashHigh = 0;
            _hashLow = 0;
            CryptographicOperations.ZeroMemory(_input);
            CryptographicOperations.ZeroMemory(_output);
            _encryptor.Dispose();
            _aes.Dispose();
        }
    }
}
