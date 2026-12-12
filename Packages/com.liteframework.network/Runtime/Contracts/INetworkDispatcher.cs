using System;

namespace LiteFramework.Network.Contracts
{
    /// <summary>定义按消息编号显式注册和调用处理器的端口。</summary>
    public interface INetworkDispatcher
    {
        void Register(int messageId, Action<ArraySegment<byte>> handler);
        void Register<T>(int messageId, INetworkMessageCodec codec, Action<T> handler);
        bool Unregister(int messageId);
        bool Dispatch(int messageId, ArraySegment<byte> payload);
    }
}
