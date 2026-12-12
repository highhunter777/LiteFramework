using System;
using System.Net;
using NUnit.Framework;

namespace LiteFramework.Network.Contracts.Tests
{
    /// <summary>验证网络契约的端点、地址规范化与质量快照。</summary>
    public sealed class NetworkContractTests
    {
        [TestCase("127.0.0.1:9000", "127.0.0.1")]
        [TestCase("[2001:db8::8]:9000", "2001:db8::8")]
        [TestCase("2001:db8::8", "2001:db8::8")]
        [TestCase("[::ffff:192.0.2.5]:9000", "192.0.2.5")]
        [TestCase("::ffff:192.0.2.5", "192.0.2.5")]
        [TestCase("example.org:9000", "")]
        [TestCase("127.0.0.1:99999", "")]
        public void RemoteAddressNormalizesIpAndRemovesPort(string value, string expected)
        {
            Assert.That(RemoteAddress.Normalize(value), Is.EqualTo(expected));
            Assert.That(RemoteAddress.Normalize(new IPEndPoint(IPAddress.Parse("::ffff:192.0.2.5"), 7)),
                Is.EqualTo("192.0.2.5"));
        }

        [Test]
        public void EndpointValidatesHostAndPortAndFormatsIpv6()
        {
            var endpoint = new NetworkEndpoint(" [::1] ", 65535);
            Assert.That(endpoint.Host, Is.EqualTo("::1"));
            Assert.That(endpoint.Port, Is.EqualTo(65535));
            Assert.That(endpoint.ToString(), Is.EqualTo("[::1]:65535"));
            Assert.That(new NetworkEndpoint("LOCALHOST", 42), Is.EqualTo(new NetworkEndpoint("localhost", 42)));
            Assert.Throws<ArgumentException>(() => new NetworkEndpoint("http://localhost", 42));
            Assert.Throws<ArgumentOutOfRangeException>(() => new NetworkEndpoint("localhost", 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new NetworkEndpoint("localhost", 65536));
        }

        [Test]
        public void QualitySnapshotDistinguishesMissingSamplesFromZero()
        {
            var missing = default(NetworkQualitySnapshot);
            Assert.That(missing.RttMs, Is.EqualTo(-1));
            Assert.That(missing.LossPermille, Is.EqualTo(-1));
            Assert.That(missing.Connected, Is.False);
            Assert.That(missing.HasSample, Is.False);
            Assert.That(new NetworkQualitySnapshot(-1, -1, true).HasSample, Is.False);
            var measured = new NetworkQualitySnapshot(0, 1000, true);
            Assert.That(measured.RttMs, Is.Zero);
            Assert.That(measured.LossPermille, Is.EqualTo(1000));
            Assert.That(measured.Connected && measured.HasSample, Is.True);
            Assert.That(new NetworkQualitySnapshot(int.MaxValue, 0, true).RttMs, Is.EqualTo(int.MaxValue));
            Assert.Throws<ArgumentOutOfRangeException>(() => new NetworkQualitySnapshot(-2, 0, true));
            Assert.Throws<ArgumentOutOfRangeException>(() => new NetworkQualitySnapshot(0, 1001, true));
        }
    }
}
