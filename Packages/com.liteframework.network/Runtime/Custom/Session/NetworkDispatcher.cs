using System;
using System.Collections.Generic;
using LiteFramework.Network.Contracts;

namespace LiteFramework.Network.Custom
{
    /// <summary>通过显式注册的委托分发业务消息。</summary>
    public sealed class NetworkDispatcher : INetworkDispatcher
    {
        private readonly Dictionary<int, Action<ArraySegment<byte>>> _handlers =
            new Dictionary<int, Action<ArraySegment<byte>>>();

        public void Register(int messageId, Action<ArraySegment<byte>> handler)
        {
            if (messageId < 0) throw new ArgumentOutOfRangeException(nameof(messageId));
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            _handlers.Add(messageId, handler);
        }

        public void Register<T>(int messageId, INetworkMessageCodec codec, Action<T> handler)
        {
            if (codec == null) throw new ArgumentNullException(nameof(codec));
            if (handler == null) throw new ArgumentNullException(nameof(handler));
            Register(messageId, payload => handler(codec.Decode<T>(payload)));
        }

        public bool Unregister(int messageId) => _handlers.Remove(messageId);

        public bool Dispatch(int messageId, ArraySegment<byte> payload)
        {
            if (!_handlers.TryGetValue(messageId, out Action<ArraySegment<byte>> handler)) return false;
            handler(payload);
            return true;
        }
    }
}
