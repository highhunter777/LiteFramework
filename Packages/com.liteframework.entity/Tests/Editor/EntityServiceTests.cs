using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Entity.Core.Contracts;
using NUnit.Framework;

namespace LiteFramework.Entity.Core.Tests
{
    /// <summary>验证实体代次、分组和异步视图归还。</summary>
    public sealed class EntityServiceTests
    {
        [Test]
        public void ReuseChangesGenerationAndAnOldHandleCannotRemoveTheNewEntity()
        {
            var factory = new Factory();
            using var service = new EntityService(factory);
            var descriptor = new EntityDescriptor(new AssetKey("hero"));
            EntityHandle first = service.SpawnAsync(descriptor, "玩家").GetAwaiter().GetResult();
            Assert.That(service.TryGetView(first, out View view), Is.True);
            Assert.That(view.Context, Is.EqualTo("玩家"));
            Assert.That(view.Handle, Is.EqualTo(first));
            Assert.That(service.Despawn(first), Is.True);
            Assert.That(view.Handle.IsValid, Is.False);

            EntityHandle next = service.SpawnAsync(descriptor).GetAwaiter().GetResult();
            Assert.That(next.Id, Is.EqualTo(first.Id));
            Assert.That(next.Generation, Is.GreaterThan(first.Generation));
            Assert.That(service.TryGetView(next, out View reused), Is.True);
            Assert.That(reused, Is.SameAs(view));
            Assert.That(service.Despawn(first), Is.False);
            Assert.That(service.TryGetView(first, out _), Is.False);
            Assert.That(service.ActiveCount, Is.EqualTo(1));
        }

        [Test]
        public void GroupAndAllReturnOnlyMatchingActiveViews()
        {
            var factory = new Factory();
            using var service = new EntityService(factory);
            var left = new EntityDescriptor(new AssetKey("hero"), "left");
            var right = new EntityDescriptor(new AssetKey("hero"), "right");
            service.SpawnAsync(left).GetAwaiter().GetResult();
            service.SpawnAsync(left).GetAwaiter().GetResult();
            EntityHandle survivor = service.SpawnAsync(right).GetAwaiter().GetResult();

            Assert.That(service.DespawnGroup("left"), Is.EqualTo(2));
            Assert.That(service.DespawnGroup("left"), Is.Zero);
            Assert.That(service.TryGetView(survivor, out _), Is.True);
            Assert.That(service.DespawnAll(), Is.EqualTo(1));
            Assert.That(service.ActiveCount, Is.Zero);
            Assert.That(factory.Released, Is.EqualTo(3));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void LateAcquireIsReturnedAfterCancellationOrDisposal(bool dispose)
        {
            var pending = new TaskCompletionSource<IEntityView>();
            var factory = new Factory { Pending = pending.Task };
            using var service = new EntityService(factory);
            using var cancellation = new CancellationTokenSource();
            var late = new View();

            // 后台执行以验证异步归还，避免阻塞编辑器同步上下文。
            Task<EntityHandle> spawn = Task.Run(async () => await service.SpawnAsync(new EntityDescriptor(new AssetKey("late")), ct: cancellation.Token));
            Assert.That(factory.Acquiring.Wait(TimeSpan.FromSeconds(5)), Is.True);
            try
            {
                if (dispose) service.Dispose();
                else cancellation.Cancel();
            }
            finally { pending.TrySetResult(late); }
            if (dispose) Assert.Throws<ObjectDisposedException>(() => spawn.GetAwaiter().GetResult());
            else Assert.Catch<OperationCanceledException>(() => spawn.GetAwaiter().GetResult());
            Assert.That(factory.Released, Is.EqualTo(1));
            Assert.That(late.BindCount, Is.Zero);
            Assert.That(late.UnbindCount, Is.Zero);
            if (dispose)
            {
                service.Dispose();
                Assert.That(factory.Cleared, Is.EqualTo(1));
            }
            else Assert.That(service.ActiveCount, Is.Zero);
        }

        [Test]
        public void FailedBindingReturnsTheViewAndDisposeIsIdempotent()
        {
            var factory = new Factory();
            using var service = new EntityService(factory);
            var descriptor = new EntityDescriptor(new AssetKey("hero"));
            Assert.Throws<InvalidOperationException>(() => service.SpawnAsync(descriptor, new InvalidOperationException()).GetAwaiter().GetResult());
            Assert.That(service.ActiveCount, Is.Zero);
            Assert.That(factory.Released, Is.EqualTo(1));

            service.SpawnAsync(descriptor).GetAwaiter().GetResult();
            service.Dispose();
            service.Dispose();
            Assert.That(factory.Released, Is.EqualTo(2));
            Assert.That(factory.Cleared, Is.EqualTo(1));
            Assert.Throws<ObjectDisposedException>(() => _ = service.ActiveCount);
        }

        private sealed class Factory : IEntityViewFactory
        {
            private readonly Stack<IEntityView> _idle = new();
            public readonly ManualResetEventSlim Acquiring = new();
            public Task<IEntityView> Pending;
            public int Released;
            public int Cleared;

            public ValueTask<IEntityView> AcquireAsync(EntityDescriptor descriptor, CancellationToken ct)
            {
                Acquiring.Set();
                if (Pending != null) return new ValueTask<IEntityView>(Pending);
                return new ValueTask<IEntityView>(_idle.Count == 0 ? new View() : _idle.Pop());
            }
            public void Release(EntityDescriptor descriptor, IEntityView view) { Released++; _idle.Push(view); }
            public void ClearPool(string group = null) { Cleared++; _idle.Clear(); }
        }

        private sealed class View : IEntityView
        {
            public EntityHandle Handle;
            public object Context;
            public int BindCount;
            public int UnbindCount;
            public void OnBind(EntityHandle handle, object context)
            {
                BindCount++;
                Handle = handle;
                Context = context;
                if (context is Exception error) throw error;
            }
            public void OnUnbind() { UnbindCount++; Handle = default; Context = null; }
        }
    }
}
