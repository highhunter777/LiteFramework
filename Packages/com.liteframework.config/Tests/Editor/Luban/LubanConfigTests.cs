using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Errors;
using LiteFramework.Config.Core;
using Luban;
using NUnit.Framework;

namespace LiteFramework.Config.Luban.Tests
{
    /// <summary>验证配置文件读取、并行调度和热重载快照。</summary>
    public sealed class LubanConfigTests
    {
        [Test]
        public void ReadsRealByteBufFromDirectoryAndHashesInOrdinalOrder() => RunAsyncTest(async () =>
        {
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                File.WriteAllBytes(Path.Combine(directory, "first.bytes"), Encode(12345));
                File.WriteAllBytes(Path.Combine(directory, "second.bytes"), Encode(-7));
                var loader = new FileLubanByteLoader(directory);
                using var left = new LubanConfigContainer<int>(loader,
                    new LubanConfigOptions { TableNames = new[] { "second", "first" } },
                    read => read("first").ReadInt() + read("second").ReadInt());
                using var right = new LubanConfigContainer<int>(loader,
                    new LubanConfigOptions { TableNames = new[] { "first", "second" }, LoadConcurrently = false },
                    read => read("second").ReadInt() + read("first").ReadInt());

                Assert.That(left.IsLoaded, Is.False);
                Assert.That(() => { _ = left.Current; }, Throws.TypeOf<InvalidOperationException>());
                Assert.That(await left.LoadAsync(), Is.EqualTo(12338));
                Assert.That(await right.LoadAsync(), Is.EqualTo(12338));
                Assert.That(left.DigestHex, Does.Match("^[0-9a-f]{64}$"));
                Assert.That(left.DigestHex, Is.EqualTo(right.DigestHex));
                Assert.That(() => loader.LoadTableBytesAsync("../first", default), Throws.ArgumentException);
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        });

        [TestCase(true)]
        [TestCase(false)]
        public void TableLoadsCanOverlapButContainerOperationsAreSerialized(bool concurrent) => RunAsyncTest(async () =>
        {
            var loader = new ControlledLoader();
            using var container = new LubanConfigContainer<int>(loader,
                new LubanConfigOptions { TableNames = new[] { "a", "b" }, LoadConcurrently = concurrent },
                read => read("a").ReadInt() + read("b").ReadInt());
            var published = new List<int>();
            container.Reloaded += published.Add;

            Task<int> initial = container.LoadAsync().AsTask();
            Task<int> same = container.LoadAsync().AsTask();
            Assert.That(loader.Reads, Is.EqualTo(concurrent ? 2 : 1));
            Assert.That(container.IsLoaded, Is.False);
            loader.Release(3);
            Assert.That(await initial, Is.EqualTo(6));
            Assert.That(await same, Is.EqualTo(6));
            Assert.That(loader.Reads, Is.EqualTo(2));

            loader.Reset();
            Task<int> first = container.ReloadAsync().AsTask();
            Task<int> second = container.ReloadAsync().AsTask();
            Assert.That(loader.Reads, Is.EqualTo(concurrent ? 4 : 3));
            Assert.That(container.Current, Is.EqualTo(6));
            loader.Release(5);
            Assert.That(await first, Is.EqualTo(10));
            Assert.That(await second, Is.EqualTo(10));
            Assert.That(loader.Reads, Is.EqualTo(6));
            Assert.That(published, Is.EqualTo(new[] { 6, 10, 10 }));
        });

        [Test]
        public void FailedValidationKeepsCurrentAndDigestThenSuccessfulReloadPublishesBoth() => RunAsyncTest(async () =>
        {
            var loader = new ControlledLoader();
            loader.Release(12);
            using var container = new LubanConfigContainer<int>(loader,
                new LubanConfigOptions { TableNames = new[] { "items" } },
                read => read("items").ReadInt(), value => value < 0 ? "数量不能为负数。" : null);
            var observed = new List<(int Tables, int Current, string Digest)>();
            container.Reloaded += tables => observed.Add((tables, container.Current, container.DigestHex));

            await container.LoadAsync();
            string original = container.DigestHex;
            loader.Reset();
            loader.Release(-2);
            try { await container.ReloadAsync(); Assert.Fail("无效配置应报告校验失败。"); }
            catch (LiteException error) { Assert.That(error.Message, Is.EqualTo("数量不能为负数。")); }
            Assert.That(container.Current, Is.EqualTo(12));
            Assert.That(container.DigestHex, Is.EqualTo(original));
            Assert.That(observed, Has.Count.EqualTo(1));

            loader.Reset();
            loader.Release(21);
            Assert.That(await container.ReloadAsync(), Is.EqualTo(21));
            Assert.That(container.DigestHex, Is.Not.EqualTo(original));
            Assert.That(observed[1], Is.EqualTo((21, 21, container.DigestHex)));
        });

        [Test]
        public void DisposingDuringLoadPreventsPublicationAndClosesContainer() => RunAsyncTest(async () =>
        {
            var loader = new ControlledLoader();
            using var container = new LubanConfigContainer<int>(loader,
                new LubanConfigOptions { TableNames = new[] { "items" } }, read => read("items").ReadInt());
            Task<int> pending = container.LoadAsync().AsTask();
            Task<int> queued = container.ReloadAsync().AsTask();

            container.Dispose();
            loader.Release(3);
            foreach (Task<int> operation in new[] { pending, queued })
            {
                try { await operation; Assert.Fail("关闭后不能发布候选配置。"); }
                catch (ObjectDisposedException) { }
            }

            Assert.That(() => { _ = container.Current; }, Throws.TypeOf<ObjectDisposedException>());
        });

        [Test]
        public void ContainerImplementsConfigSnapshotContract() => RunAsyncTest(async () =>
        {
            var loader = new ControlledLoader();
            loader.Release(14);
            using var container = new LubanConfigContainer<int>(loader,
                new LubanConfigOptions { TableNames = new[] { "items" } }, read => read("items").ReadInt());
            IConfigSnapshotService<int> service = container;
            ConfigSnapshot<int> notified = null;
            service.Reloaded += snapshot => notified = snapshot;
            Assert.That(await service.LoadAsync(), Is.EqualTo(14));
            Assert.That(service.CurrentSnapshot.Value, Is.EqualTo(14));
            Assert.That(service.CurrentSnapshot.Version, Is.EqualTo(1));
            Assert.That(notified.Version, Is.EqualTo(1));
        });

        private static void RunAsyncTest(Func<Task> run) => Task.Run(run).GetAwaiter().GetResult();

        private static byte[] Encode(int value)
        {
            var buffer = new ByteBuf();
            buffer.WriteInt(value);
            return buffer.CopyData();
        }

        private sealed class ControlledLoader : ILubanByteLoader
        {
            private TaskCompletionSource<byte[]> _gate;
            public int Reads { get; private set; }

            public ControlledLoader() => Reset();

            public void Reset() => _gate = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            public void Release(int value) => _gate.SetResult(Encode(value));

            public async ValueTask<byte[]> LoadTableBytesAsync(string tableName, CancellationToken ct)
            {
                Reads++;
                return (byte[])(await _gate.Task).Clone();
            }
        }
    }
}
