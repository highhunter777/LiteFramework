// Responsibility: Verifies pure C# clock, event, flow, state-machine, pool, scope, and buffer primitives.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Buffers;
using LiteFramework.Core.Clock;
using LiteFramework.Core.Event;
using LiteFramework.Core.Fsm;
using LiteFramework.Core.Flow;
using LiteFramework.Core.Pool;
using LiteFramework.Core.Scope;
using LiteFramework.Core.Simulation;
using LiteFramework.Core.Threading;
using NUnit.Framework;

namespace LiteFramework.Core.Tests
{
    public sealed class CorePrimitiveTests
    {
        [Test]
        public void FixedStepClockCapsWorkAndRingBufferOverwritesOldest()
        {
            var clock = new FixedStepClock(0.1f, 1f, 2);
            Assert.That(clock.Advance(0.5f, _ => { }), Is.EqualTo(2));
            var buffer = new RingBuffer<int>(2);
            buffer.Push(1); buffer.Push(2); buffer.Push(3);
            Assert.That(buffer[0], Is.EqualTo(2));
            Assert.That(buffer[1], Is.EqualTo(3));
        }

        [Test]
        public void PoolReusesItemsAndScopeDisposesOwnedResources()
        {
            int created = 0;
            var pool = new ObjectPool<object>(() => { created++; return new object(); });
            object item = pool.Acquire(); pool.Release(item);
            Assert.That(pool.Acquire(), Is.SameAs(item));
            Assert.That(created, Is.EqualTo(1));
            bool disposed = false;
            var scope = new LifetimeScope("test");
            scope.Own(() => disposed = true);
            scope.Dispose();
            Assert.That(disposed, Is.True);
            Assert.That(scope.IsDisposed, Is.True);
        }

        [Test]
        public void EventBusDispatchesAndRejectsUseAfterDispose()
        {
            var bus = new EventBus();
            int received = 0;
            bus.Subscribe<TestEvent>(_ => received++);
            bus.Publish(new TestEvent());
            Assert.That(received, Is.EqualTo(1));
            bus.Dispose();
            Assert.Throws<ObjectDisposedException>(() => bus.Publish(new TestEvent()));
        }

        [Test]
        public void SynchronousStateMachineEntersAndTicksCurrentState()
        {
            var context = new TestContext();
            var state = new TestState(new StateId(1));
            var machine = new StateMachine<TestContext>(context);
            machine.RegisterState(state);
            machine.Start(state.Id);
            machine.Tick(0.02f);
            Assert.That(context.Entered, Is.EqualTo(1));
            Assert.That(context.Ticked, Is.EqualTo(1));
        }

        [Test]
        public void HierarchicalStateMachineResolvesDefaultChild()
        {
            var context = new TestContext();
            var root = new TestHierarchicalState(new StateId(1));
            var child = new TestHierarchicalState(new StateId(2));
            var machine = new HierarchicalStateMachine<TestContext>(context);
            machine.RegisterState(root, defaultChildId: child.Id);
            machine.RegisterState(child, parentId: root.Id);
            machine.Start(root.Id);
            machine.Tick(0.02f);
            Assert.That(machine.CurrentLeafId, Is.EqualTo(child.Id));
            Assert.That(context.Entered, Is.EqualTo(2));
        }

        [Test]
        public void FlowStageMachineAppliesQueuedTransitionAndCancelsPreviousStage()
        {
            var order = new List<int>();
            var first = new Procedure(order, 1);
            var second = new Procedure(order, 2);
            var machine = new StageMachine<int, object>("test", (1, first), (2, second));
            machine.Start(1);
            Assert.That(machine.Request(2), Is.True);
            Assert.That(machine.Current, Is.EqualTo(1));
            machine.Tick(0.1f);
            Assert.That(first.Token.IsCancellationRequested, Is.True);
            Assert.That(second.Token.IsCancellationRequested, Is.False);
            machine.Reset();
            Assert.That(second.Token.IsCancellationRequested, Is.True);
            CollectionAssert.AreEqual(new[] { 1, 2 }, order);
        }

        [Test]
        public void GameClockAppliesPauseAndDeltaCap()
        {
            var clock = new GameClock("test");
            clock.Tick(0.5f);
            Assert.That(clock.ScaledDelta, Is.EqualTo(0.1f).Within(0.0001f));
            clock.Paused = true;
            clock.Tick(0.05f);
            Assert.That(clock.ScaledDelta, Is.Zero);
        }

        [Test]
        public void TimelineRunsActionsAtClockPosition()
        {
            var clock = new GameClock("test");
            var runner = new GameTimelineRunner(clock);
            int calls = 0;
            runner.CreateTimeline().At(0.05f, () => calls++).Start();
            clock.Tick(0.1f);
            runner.Tick(0.1f);
            Assert.That(calls, Is.EqualTo(1));
        }

        [Test]
        public void DispatcherAndPoolRejectUseAfterDispose()
        {
            var dispatcher = new MainThreadDispatcher();
            dispatcher.Dispose();
            Assert.Throws<ObjectDisposedException>(() => dispatcher.Post(() => { }));
            var pool = new ObjectPool<object>(() => new object());
            pool.Dispose();
            Assert.Throws<ObjectDisposedException>(() => pool.Acquire());
        }

        private sealed class TestEvent { }
        private sealed class TestContext { public int Entered; public int Ticked; }
        private sealed class TestState : IState<TestContext>
        {
            public TestState(StateId id) { Id = id; }
            public StateId Id { get; }
            public int Priority => 0;
            public bool IsTerminal => false;
            public bool CanEnter(TestContext context) => true;
            public bool CanExit(TestContext context) => true;
            public void OnEnter(TestContext context) => context.Entered++;
            public void OnTick(TestContext context, float fixedDt) => context.Ticked++;
            public void OnExit(TestContext context) { }
        }
        private sealed class TestHierarchicalState : IHState<TestContext>
        {
            public TestHierarchicalState(StateId id) { Id = id; }
            public StateId Id { get; }
            public int Priority => 0;
            public bool IsTerminal => false;
            public bool CanEnter(TestContext context) => true;
            public bool CanExit(TestContext context) => true;
            public void OnEnter(TestContext context) => context.Entered++;
            public void OnTick(TestContext context, float fixedDt) => context.Ticked++;
            public void OnExit(TestContext context) { }
        }
        private sealed class Procedure : ProcedureStageBase<int, object>
        {
            private readonly List<int> _order;
            private readonly int _value;
            public Procedure(List<int> order, int value) { _order = order; _value = value; }
            public CancellationToken Token { get; private set; }
            protected override Task RunAsync(IStageHost<int, object> host, object request, CancellationToken ct)
            {
                Token = ct;
                _order.Add(_value);
                return Task.Delay(Timeout.Infinite, ct);
            }
        }
    }
}
