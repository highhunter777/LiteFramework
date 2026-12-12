using System;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace LiteFramework.Config.Core.Tests
{
    /// <summary>验证配置快照加载、校验、原子发布与关闭行为。</summary>
    public sealed class ConfigSnapshotServiceTests
    {
        [Test]
        public void ReloadPublishesVersionAndRejectedValueKeepsPreviousSnapshot()
        {
            var source = new Source();
            using var service = new ConfigSnapshotService<int>(source, value => value < 0 ? "invalid" : null);
            int events = 0;
            service.Reloaded += _ => events++;
            source.Value = new ConfigLoadResult<int>(2, "a");
            Assert.That(service.LoadAsync().GetAwaiter().GetResult(), Is.EqualTo(2));
            source.Value = new ConfigLoadResult<int>(-1, "bad");
            Assert.Throws<InvalidOperationException>(() => service.ReloadAsync().GetAwaiter().GetResult());
            Assert.That(service.CurrentSnapshot.Version, Is.EqualTo(1));
            Assert.That(service.DigestHex, Is.EqualTo("a"));
            source.Value = new ConfigLoadResult<int>(3, "b");
            service.ReloadAsync().GetAwaiter().GetResult();
            Assert.That(service.CurrentSnapshot.Version, Is.EqualTo(2));
            Assert.That(events, Is.EqualTo(2));
        }

        [Test]
        public void ConcurrentLoadCallsAreSerializedAndDisposeProtectsAccess()
        {
            var source = new Source();
            using var service = new ConfigSnapshotService<int>(source);
            source.Value = new ConfigLoadResult<int>(7, "x");
            Task<int> first = service.LoadAsync().AsTask();
            Task<int> second = service.LoadAsync().AsTask();
            Assert.That(Task.WhenAll(first, second).GetAwaiter().GetResult(), Is.EqualTo(new[] { 7, 7 }));
            Assert.That(source.Count, Is.EqualTo(1));
            service.Dispose();
            Assert.Throws<ObjectDisposedException>(() => _ = service.Current);
        }

        private sealed class Source : IConfigSource<int>
        {
            public ConfigLoadResult<int> Value;
            public int Count;
            public ValueTask<ConfigLoadResult<int>> LoadAsync(CancellationToken ct = default)
            { Count++; return new ValueTask<ConfigLoadResult<int>>(Value); }
        }
    }
}
