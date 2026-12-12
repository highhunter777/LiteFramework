using System;
using System.Buffers.Binary;

namespace LiteFramework.Network.Custom
{
    /// <summary>读写联机会话的业务帧与控制帧。</summary>
    public static class NetworkPacketFramer
    {
        private const int HeaderSize = 1 + sizeof(int);

        /// <summary>标识业务消息、心跳和质量探针帧。</summary>
        public enum FrameKind : byte
        {
            Message = 1,
            Ping,
            Pong,
            Probe,
            ProbeReply
        }

        public static ArraySegment<byte> WriteMessage(int messageId, ArraySegment<byte> payload)
        {
            if (messageId < 0) throw new ArgumentOutOfRangeException(nameof(messageId));
            return Write(FrameKind.Message, messageId, payload);
        }

        public static bool TryRead(ArraySegment<byte> packet, out FrameKind kind, out int id,
            out ArraySegment<byte> payload)
        {
            kind = default;
            id = default;
            payload = default;
            if (packet.Count < HeaderSize) return false;

            ReadOnlySpan<byte> bytes = packet.AsSpan();
            FrameKind frameKind = (FrameKind)bytes[0];
            int frameId = BinaryPrimitives.ReadInt32BigEndian(bytes.Slice(1));
            if (frameKind < FrameKind.Message || frameKind > FrameKind.ProbeReply || frameId < 0 ||
                (frameKind != FrameKind.Message && packet.Count != HeaderSize)) return false;

            kind = frameKind;
            id = frameId;
            payload = new ArraySegment<byte>(packet.Array, packet.Offset + HeaderSize, packet.Count - HeaderSize);
            return true;
        }

        public static bool TryCreateControlReply(ArraySegment<byte> packet, out ArraySegment<byte> reply)
        {
            reply = default;
            if (!TryRead(packet, out FrameKind kind, out int id, out _)) return false;
            if (kind == FrameKind.Ping) reply = WriteControl(FrameKind.Pong, id);
            else if (kind == FrameKind.Probe) reply = WriteControl(FrameKind.ProbeReply, id);
            return reply.Array != null;
        }

        internal static ArraySegment<byte> WriteControl(FrameKind kind, int id) => Write(kind, id, default);

        private static ArraySegment<byte> Write(FrameKind kind, int id, ArraySegment<byte> payload)
        {
            var packet = new byte[checked(HeaderSize + payload.Count)];
            packet[0] = (byte)kind;
            BinaryPrimitives.WriteInt32BigEndian(packet.AsSpan(1), id);
            payload.AsSpan().CopyTo(packet.AsSpan(HeaderSize));
            return new ArraySegment<byte>(packet);
        }
    }
}
