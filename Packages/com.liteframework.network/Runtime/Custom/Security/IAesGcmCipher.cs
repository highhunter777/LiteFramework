using System;

namespace LiteFramework.Network.Custom
{
    /// <summary>定义带附加认证数据的 AES-GCM 加密与解密端口。</summary>
    public interface IAesGcmCipher : IDisposable
    {
        void Encrypt(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> plaintext, Span<byte> ciphertext,
            Span<byte> tag, ReadOnlySpan<byte> associatedData);

        bool TryDecrypt(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> ciphertext, ReadOnlySpan<byte> tag,
            Span<byte> plaintext, ReadOnlySpan<byte> associatedData);
    }
}
