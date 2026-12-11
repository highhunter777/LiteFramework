// Responsibility: Owns presentation components, orders their ticks and rolls back failed registration.
using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using LiteFramework.Core.Clock;
using LiteFramework.Core.Event;
using LiteFramework.Core.Scope;

namespace LiteFramework.Runtime.Presentation
{
    /// <summary>表现组件帧更新阶段（值越小越先执行）。</summary>
    public static class PresentationPhases
    {
        public const int PreSync = 0;
        public const int EntityMotion = 10;
        public const int WorldFx = 20;
        public const int Audio = 30;
        public const int Hud = 40;
        public const int Camera = 50;
    }

    /// <summary>
    /// 通用表现组件契约：依附于作用域事件总线与表现宿主运行，
    /// 订阅句柄由宿主托管并在移除或宿主释放时自动解绑。
    /// </summary>
    public interface IPresentationComponent : IDisposable
    {
        int Phase { get; }
        int Order { get; }
        void Attach(IEventBus events, SubscriptionBag subscriptions);
        void Tick(float deltaSeconds);
    }

    /// <summary>表现组件基类：封装事件订阅托管、释放守卫与可选帧更新。</summary>
    public abstract class PresentationComponentBase : IPresentationComponent
    {
        private IEventBus _events;
        private SubscriptionBag _subscriptions;
        private bool _attached;
        private bool _disposed;

        protected PresentationComponentBase(int phase = PresentationPhases.WorldFx, int order = 0)
        {
            Phase = phase;
            Order = order;
        }

        public int Phase { get; }
        public int Order { get; }
        protected IEventBus Events => _events;
        protected SubscriptionBag Subscriptions => _subscriptions;
        protected bool IsAttached => _attached && !_disposed;
        protected bool IsDisposed => _disposed;

        public void Attach(IEventBus events, SubscriptionBag subscriptions)
        {
            if (_disposed) throw new ObjectDisposedException(GetType().Name);
            if (_attached) throw new InvalidOperationException($"{GetType().Name} 已挂载，禁止重复 Attach");
            _events = events;
            _subscriptions = subscriptions ?? throw new ArgumentNullException(nameof(subscriptions));
            _attached = true;
            OnAttach();
        }

        public void Tick(float deltaSeconds)
        {
            if (_disposed) throw new ObjectDisposedException(GetType().Name);
            if (!_attached) throw new InvalidOperationException("Attach the presentation component before ticking.");
            OnTick(deltaSeconds);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _attached = false;
            try
            {
                OnDispose();
            }
            finally
            {
                _events = null;
                _subscriptions = null;
            }
        }

        protected IEventSubscription Subscribe<TEvent>(Action<TEvent> handler) where TEvent : class
        {
            if (_events == null || _events.IsDisposed || _subscriptions == null) return null;
            return _events.Subscribe(_subscriptions, handler);
        }

        protected IEventSubscription SubscribeSignal<TSignal>(SignalHandler<TSignal> handler)
            where TSignal : struct
        {
            if (_events == null || _events.IsDisposed || _subscriptions == null) return null;
            return _events.SubscribeSignal(_subscriptions, handler);
        }

        protected virtual void OnAttach() { }
        protected virtual void OnTick(float deltaSeconds) { }
        protected virtual void OnDispose() { }
    }

    /// <summary>
    /// 作用域表现宿主：按 <see cref="PresentationPhases"/> 与 <see cref="IPresentationComponent.Order"/>
    /// 有序驱动全部表现组件，并在释放时按注册逆序自动摘除订阅与释放组件。
    /// </summary>
    public sealed class PresentationHost : ITickable, IDisposable
    {
        private sealed class Entry
        {
            public readonly IPresentationComponent Component;
            public readonly SubscriptionBag Subscriptions;
            public readonly int RegistrationSeq;

            public Entry(IPresentationComponent component, SubscriptionBag subscriptions, int registrationSeq)
            {
                Component = component;
                Subscriptions = subscriptions;
                RegistrationSeq = registrationSeq;
            }
        }

        private readonly IEventBus _events;
        private readonly bool _ownsEventBus;
        private readonly List<Entry> _ordered = new List<Entry>(16);
        private readonly List<Entry> _registrationOrder = new List<Entry>(16);
        private int _nextSeq;
        private bool _disposed;

        public PresentationHost(IEventBus events, bool ownsEventBus = false)
        {
            _events = events ?? throw new ArgumentNullException(nameof(events));
            _ownsEventBus = ownsEventBus;
        }

        public IEventBus Events => _events;
        public int Count => _ordered.Count;
        public bool IsDisposed => _disposed;

        /// <summary>挂载并接入表现组件；挂载失败时立即回滚订阅与释放组件。</summary>
        public T Add<T>(T component) where T : class, IPresentationComponent
        {
            ThrowIfDisposed();
            if (component == null) throw new ArgumentNullException(nameof(component));
            for (int i = 0; i < _registrationOrder.Count; i++)
            {
                if (ReferenceEquals(_registrationOrder[i].Component, component))
                    throw new InvalidOperationException($"表现组件重复注册：{component.GetType().Name}");
            }

            var bag = new SubscriptionBag();
            try
            {
                component.Attach(_events, bag);
            }
            catch
            {
                try { bag.Dispose(); } catch { /* 保持原始挂载异常 */ }
                try { component.Dispose(); } catch { /* 保持原始挂载异常 */ }
                throw;
            }

            var entry = new Entry(component, bag, ++_nextSeq);
            _registrationOrder.Add(entry);
            InsertOrdered(entry);
            return component;
        }

        /// <summary>移除并释放指定表现组件（先退订，再 Dispose）；未注册返回 false。</summary>
        public bool Remove(IPresentationComponent component)
        {
            ThrowIfDisposed();
            if (component == null) throw new ArgumentNullException(nameof(component));
            int regIndex = -1;
            for (int i = 0; i < _registrationOrder.Count; i++)
            {
                if (ReferenceEquals(_registrationOrder[i].Component, component))
                {
                    regIndex = i;
                    break;
                }
            }
            if (regIndex < 0) return false;

            Entry entry = _registrationOrder[regIndex];
            _registrationOrder.RemoveAt(regIndex);
            _ordered.Remove(entry);
            DisposeEntry(entry);
            return true;
        }

        /// <summary>按类型查找首个已注册的表现组件。</summary>
        public T Find<T>() where T : class, IPresentationComponent
        {
            ThrowIfDisposed();
            for (int i = 0; i < _registrationOrder.Count; i++)
            {
                if (_registrationOrder[i].Component is T matched)
                    return matched;
            }
            return null;
        }

        /// <summary>按 (Phase, Order, 注册序) 推进全部表现组件。</summary>
        public void Tick(float deltaSeconds)
        {
            ThrowIfDisposed();
            for (int i = 0; i < _ordered.Count; i++)
            {
                if (_disposed) return;
                _ordered[i].Component.Tick(deltaSeconds);
            }
        }

        /// <summary>仅推进指定阶段的表现组件。</summary>
        public void TickPhase(int phase, float deltaSeconds)
        {
            ThrowIfDisposed();
            for (int i = 0; i < _ordered.Count; i++)
            {
                if (_disposed) return;
                IPresentationComponent comp = _ordered[i].Component;
                if (comp.Phase == phase)
                    comp.Tick(deltaSeconds);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            List<Exception> errors = null;
            for (int i = _registrationOrder.Count - 1; i >= 0; i--)
            {
                Entry entry = _registrationOrder[i];
                try { entry.Subscriptions.Dispose(); }
                catch (Exception ex) { (errors ??= new List<Exception>()).Add(ex); }

                try { entry.Component.Dispose(); }
                catch (Exception ex) { (errors ??= new List<Exception>()).Add(ex); }
            }

            _registrationOrder.Clear();
            _ordered.Clear();

            if (_ownsEventBus)
            {
                try { _events.Dispose(); }
                catch (Exception ex) { (errors ??= new List<Exception>()).Add(ex); }
            }

            if (errors != null)
            {
                if (errors.Count == 1) ExceptionDispatchInfo.Capture(errors[0]).Throw();
                throw new AggregateException("PresentationHost 释放期间发生多个异常", errors);
            }
        }

        private void InsertOrdered(Entry entry)
        {
            int insertAt = _ordered.Count;
            for (int i = 0; i < _ordered.Count; i++)
            {
                Entry current = _ordered[i];
                int cmp = ((int)entry.Component.Phase).CompareTo((int)current.Component.Phase);
                if (cmp == 0) cmp = entry.Component.Order.CompareTo(current.Component.Order);
                if (cmp == 0) cmp = entry.RegistrationSeq.CompareTo(current.RegistrationSeq);
                if (cmp < 0)
                {
                    insertAt = i;
                    break;
                }
            }
            _ordered.Insert(insertAt, entry);
        }

        private static void DisposeEntry(Entry entry)
        {
            Exception subError = null;
            try { entry.Subscriptions.Dispose(); }
            catch (Exception ex) { subError = ex; }

            try { entry.Component.Dispose(); }
            catch (Exception compError)
            {
                if (subError != null) throw new AggregateException(subError, compError);
                throw;
            }

            if (subError != null) throw subError;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(PresentationHost));
        }
    }
}
