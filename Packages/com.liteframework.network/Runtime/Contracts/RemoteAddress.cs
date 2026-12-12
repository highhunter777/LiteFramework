using System.Globalization;
using System.Net;

namespace LiteFramework.Network.Contracts
{
    /// <summary>将远端 IP 地址统一为不带端口的文本。</summary>
    public static class RemoteAddress
    {
        public static string Normalize(IPEndPoint endpoint) => Format(endpoint?.Address);

        public static string Normalize(string address)
        {
            if (string.IsNullOrWhiteSpace(address)) return string.Empty;
            address = address.Trim();
            if (IPAddress.TryParse(address, out IPAddress ip)) return Format(ip);

            int split = address[0] == '[' ? address.IndexOf(']') + 1 : address.IndexOf(':');
            if (split <= 0 || split >= address.Length || address[split] != ':' ||
                !ushort.TryParse(address.Substring(split + 1), NumberStyles.None, CultureInfo.InvariantCulture, out _))
                return string.Empty;
            return IPAddress.TryParse(address.Substring(0, split), out ip) ? Format(ip) : string.Empty;
        }

        private static string Format(IPAddress ip) =>
            ip == null ? string.Empty : (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString();
    }
}
