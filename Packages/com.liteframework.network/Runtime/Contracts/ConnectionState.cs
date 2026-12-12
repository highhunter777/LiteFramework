namespace LiteFramework.Network.Contracts
{
    /// <summary>描述客户端会话的连接状态。</summary>
    public enum ConnectionState
    {
        Disconnected,
        Connecting,
        Connected,
        Reconnecting
    }
}
