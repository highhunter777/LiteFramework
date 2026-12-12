using System;
using LiteFramework.Network.Contracts;

namespace LiteFramework.Network.Custom
{
    /// <summary>统一检查传输端口、交付模式和待发送负载。</summary>
    internal static class TransportArguments
    {
        internal static ushort ServerPort(int port)
        {
            if (port < 0 || port > ushort.MaxValue) throw new ArgumentOutOfRangeException(nameof(port));
            return (ushort)port;
        }

        internal static void ValidateDelivery(DeliveryMode mode)
        {
            if (mode != DeliveryMode.ReliableOrdered && mode != DeliveryMode.Unreliable)
                throw new ArgumentOutOfRangeException(nameof(mode));
        }

        internal static void ValidatePayload(ArraySegment<byte> data, DeliveryMode mode)
        {
            if (data.Array == null) throw new ArgumentException("负载必须有底层数组。", nameof(data));
            ValidateDelivery(mode);
        }
    }
}
