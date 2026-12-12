using System;

namespace LiteFramework.Network.Contracts
{
    /// <summary>表示客户端可连接的主机与端口。</summary>
    public readonly struct NetworkEndpoint : IEquatable<NetworkEndpoint>
    {
        public string Host { get; }
        public int Port { get; }

        public NetworkEndpoint(string host, int port)
        {
            if (host == null) throw new ArgumentNullException(nameof(host));
            host = host.Trim();
            if (Uri.CheckHostName(host) == UriHostNameType.Unknown)
                throw new ArgumentException("主机名或 IP 地址无效。", nameof(host));
            if (port < 1 || port > 65535) throw new ArgumentOutOfRangeException(nameof(port));
            Host = host[0] == '[' ? host.Substring(1, host.Length - 2) : host;
            Port = port;
        }

        public bool Equals(NetworkEndpoint other) =>
            Port == other.Port && StringComparer.OrdinalIgnoreCase.Equals(Host, other.Host);

        public override bool Equals(object obj) => obj is NetworkEndpoint other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(
            Host == null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(Host), Port);

        public override string ToString() => Host == null ? string.Empty :
            Host.IndexOf(':') >= 0 ? $"[{Host}]:{Port}" : $"{Host}:{Port}";
    }
}
