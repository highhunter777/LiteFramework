using System;

namespace LiteFramework.Network.Contracts
{
    /// <summary>定义业务消息与负载字节的转换端口。</summary>
    public interface INetworkMessageCodec
    {
        ArraySegment<byte> Encode<T>(int messageId, T message);
        T Decode<T>(ArraySegment<byte> payload);
    }
}
