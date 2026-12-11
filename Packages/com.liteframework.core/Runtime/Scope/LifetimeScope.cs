// Responsibility: Provides LifetimeScope primitives for the LiteFramework core.
using System;
using System.Collections.Generic;
using System.Threading;
using LiteFramework.Core.Logging;

namespace LiteFramework.Core.Scope
{
    /// <summary>
    /// 生命周期作用域：统一承载异步取消（<see cref="Token"/>）、<see cref="IDisposable"/> 资源与装配实例的 LIFO 逆序释放。
    /// 本类型不暴露任何服务查询接口，编译期禁止业务层将其当作 Service Locator。
    /// </summary>
    public sealed class LifetimeScope : IDisposable
    {
        private readonly object _gate = new object();
        private readonly List<IDisposable> _owned = new List<IDisposable>();
        private readonly CancellationTokenSource _cts;
        private readonly List<Exception> _disposeFailures = new List<Exception>();
        private bool _disposed;

        /// <summary>作用域名（诊断/日志定位用，非唯一键）。</summary>
        public string Name { get; }

        /// <summary>本作用域的取消令牌：Cancel/Dispose/父级取消都会使其失效。</summary>
        public CancellationToken Token { get; }

        /// <summary>父作用域（null = 根）。仅作诊断链路展示，不做双向引用。</summary>
        public LifetimeScope Parent { get; }

        /// <summary>已登记未释放的资源数（诊断/测试断言用）。</summary>
        public int OwnedCount { get { lock (_gate) { return _owned.Count; } } }

        /// <summary>是否已完成释放（幂等标记）。</summary>
        public bool IsDisposed { get { lock (_gate) { return _disposed; } } }

        /// <summary>聚合释放期捕获的异常（按释放顺序；不抛出——上报语义）。</summary>
        public IReadOnlyList<Exception> DisposeFailures { get { lock (_gate) { return _disposeFailures; } } }

        public LifetimeScope(string name, LifetimeScope parent = null, CancellationToken externalCancellationToken = default)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Parent = parent;

            if (parent != null && externalCancellationToken != default)
                throw new ArgumentException("父作用域与外部令牌不可同时指定（取消来源必须唯一可解释）", nameof(externalCancellationToken));

            if (parent != null)
                _cts = CancellationTokenSource.CreateLinkedTokenSource(parent.Token);
            else if (externalCancellationToken != default)
                _cts = CancellationTokenSource.CreateLinkedTokenSource(externalCancellationToken);
            else
                _cts = new CancellationTokenSource();

            Token = _cts.Token;
        }

        /// <summary>通过装配构建器创建作用域：统一完成工厂注册、依赖注入、实例化与自动纳管，失败自动逆序回滚。</summary>
        public static LifetimeScope Build(string name, Action<LifetimeScopeBuilder> configure,
            LifetimeScope parent = null, CancellationToken externalCancellationToken = default)
        {
            var builder = new LifetimeScopeBuilder(name, parent, externalCancellationToken);
            configure(builder);
            return builder.Build();
        }

        /// <summary>创建子作用域：子 Scope 链接父级 CTS（父取消级联子），子 Dispose 不影响父。</summary>
        public LifetimeScope CreateChild(string childName)
        {
            return new LifetimeScope(childName, this);
        }

        /// <summary>通过装配构建器创建子作用域。</summary>
        public LifetimeScope CreateChild(string childName, Action<LifetimeScopeBuilder> configure)
        {
            return Build(childName, configure, parent: this);
        }

        /// <summary>
        /// 登记一个可释放资源（按引用去重，返回资源本身便于链式使用）。
        /// 已释放后登记会就地释放并抛 <see cref="ObjectDisposedException"/>。
        /// </summary>
        public T Register<T>(T disposable) where T : IDisposable
        {
            if (disposable == null) throw new ArgumentNullException(nameof(disposable));
            lock (_gate)
            {
                if (_disposed)
                {
                    disposable.Dispose();
                    throw new ObjectDisposedException(nameof(LifetimeScope), $"作用域 {Name} 已释放——登记进已死作用域的资源被就地释放");
                }
                for (int i = 0; i < _owned.Count; i++)
                    if (ReferenceEquals(_owned[i], disposable)) return disposable;
                _owned.Add(disposable);
            }
            return disposable;
        }

        /// <summary>登记一段同步清理委托，随作用域逆序执行。</summary>
        public void Own(Action onDispose)
        {
            Register(new DelegatedDisposable(onDispose));
        }

        /// <summary>主动取消本作用域（只切断异步，不释放资源）。</summary>
        public void Cancel()
        {
            try { _cts.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        /// <summary>逆序释放全部登记资源并取消令牌；单项异常聚合进 <see cref="DisposeFailures"/>，幂等。</summary>
        public void Dispose()
        {
            List<IDisposable> toRelease;
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                toRelease = new List<IDisposable>(_owned);
                _owned.Clear();
            }

            try { _cts.Cancel(); }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { lock (_gate) _disposeFailures.Add(ex); }

            for (int i = toRelease.Count - 1; i >= 0; i--)
            {
                try { toRelease[i].Dispose(); }
                catch (Exception ex) { lock (_gate) _disposeFailures.Add(ex); }
            }

            _cts.Dispose();
        }
    }

    /// <summary>
    /// 仅在装配期有效的依赖解析器：<see cref="LifetimeScopeBuilder.Build"/> 完成后即失效，禁止缓存为 Service Locator。
    /// </summary>
    public interface IScopeResolver
    {
        LifetimeScope Scope { get; }
        T Get<T>();
    }

    /// <summary>
    /// 作用域装配构建器：集中登记工厂与已有实例，<see cref="Build"/> 按依赖顺序实例化并自动将所有 <see cref="IDisposable"/>
    /// 纳管到 <see cref="LifetimeScope"/>；任一工厂失败自动逆序释放已建实例。
    /// </summary>
    public sealed class LifetimeScopeBuilder : IScopeResolver
    {
        private readonly LifetimeScope _scope;
        private readonly Dictionary<Type, Func<IScopeResolver, object>> _factories = new Dictionary<Type, Func<IScopeResolver, object>>();
        private readonly Dictionary<Type, object> _instances = new Dictionary<Type, object>();
        private readonly List<Type> _registrationOrder = new List<Type>();
        private readonly HashSet<Type> _resolving = new HashSet<Type>();
        private bool _built;

        public LifetimeScopeBuilder(string name, LifetimeScope parent = null, CancellationToken externalCancellationToken = default)
            : this(new LifetimeScope(name, parent, externalCancellationToken))
        {
        }

        public LifetimeScopeBuilder(LifetimeScope existingScope)
        {
            _scope = existingScope ?? throw new ArgumentNullException(nameof(existingScope));
        }

        public LifetimeScope Scope => _scope;

        /// <summary>注入外部已有实例；<paramref name="own"/> 为 true 且实现 <see cref="IDisposable"/> 时纳入本域回收。</summary>
        public LifetimeScopeBuilder AddInstance<T>(T instance, bool own = false)
        {
            EnsureOpen();
            _instances[typeof(T)] = instance;
            if (own && instance is IDisposable disposable)
                _scope.Register(disposable);
            return this;
        }

        /// <summary>注册工厂：生产实例并自动纳管 <see cref="IDisposable"/>。</summary>
        public LifetimeScopeBuilder Add<T>(Func<IScopeResolver, T> factory)
        {
            EnsureOpen();
            Type type = typeof(T);
            _factories[type] = r => factory(r);
            _registrationOrder.Add(type);
            return this;
        }

        /// <summary>注册实现并以接口暴露，底层同一实例只生产、释放一次。</summary>
        public LifetimeScopeBuilder Add<TService, TImpl>(Func<IScopeResolver, TImpl> factory) where TImpl : TService
        {
            EnsureOpen();
            Add(factory);
            Type serviceType = typeof(TService);
            _factories[serviceType] = r => r.Get<TImpl>();
            _registrationOrder.Add(serviceType);
            return this;
        }

        /// <summary>将已注册的具体类型别名暴露为另一个接口类型。</summary>
        public LifetimeScopeBuilder Alias<TService, TImpl>() where TImpl : TService
        {
            EnsureOpen();
            Type serviceType = typeof(TService);
            _factories[serviceType] = r => r.Get<TImpl>();
            _registrationOrder.Add(serviceType);
            return this;
        }

        /// <summary>登记清理委托，随作用域逆序执行。</summary>
        public LifetimeScopeBuilder Own(Action onDispose)
        {
            EnsureOpen();
            _scope.Own(onDispose);
            return this;
        }

        public T Get<T>()
        {
            EnsureOpen();
            return (T)Resolve(typeof(T));
        }

        /// <summary>实例化全部已注册项并封闭构建器；途中任何异常都会自动逆序回滚已建实例。</summary>
        public LifetimeScope Build()
        {
            EnsureOpen();
            try
            {
                for (int i = 0; i < _registrationOrder.Count; i++)
                    Resolve(_registrationOrder[i]);
                _built = true;
                _factories.Clear();
                _instances.Clear();
                _registrationOrder.Clear();
                _resolving.Clear();
                return _scope;
            }
            catch
            {
                _built = true;
                _scope.Dispose();
                throw;
            }
        }

        /// <summary>实例化全部已注册项，并提取组合根入口投影后封闭构建器。</summary>
        public LifetimeScope Build<TEntry>(Func<IScopeResolver, TEntry> entryFactory, out TEntry entry)
        {
            EnsureOpen();
            try
            {
                for (int i = 0; i < _registrationOrder.Count; i++)
                    Resolve(_registrationOrder[i]);
                entry = entryFactory(this);
                _built = true;
                _factories.Clear();
                _instances.Clear();
                _registrationOrder.Clear();
                _resolving.Clear();
                return _scope;
            }
            catch
            {
                _built = true;
                _scope.Dispose();
                throw;
            }
        }

        private object Resolve(Type type)
        {
            if (_instances.TryGetValue(type, out object existing))
                return existing;

            if (!_factories.TryGetValue(type, out Func<IScopeResolver, object> factory))
                throw new InvalidOperationException($"作用域 {_scope.Name} 未注册类型 {type.FullName}");

            if (!_resolving.Add(type))
                throw new InvalidOperationException($"作用域 {_scope.Name} 存在循环依赖：{type.FullName}");

            try
            {
                object created = factory(this);
                _instances[type] = created;
                if (created is IDisposable disposable)
                    _scope.Register(disposable);
                return created;
            }
            finally
            {
                _resolving.Remove(type);
            }
        }

        private void EnsureOpen()
        {
            if (_built)
                throw new ObjectDisposedException(nameof(LifetimeScopeBuilder), $"作用域 {_scope.Name} 已完成装配，禁止继续解析或注册");
        }
    }

    /// <summary>
    /// 委托式可释放对象：把一段清理动作包装成 <see cref="IDisposable"/>。
    /// </summary>
    public sealed class DelegatedDisposable : IDisposable
    {
        private Action _onDispose;

        public DelegatedDisposable(Action onDispose)
        {
            _onDispose = onDispose ?? throw new ArgumentNullException(nameof(onDispose));
        }

        public void Dispose()
        {
            Action action = _onDispose;
            if (action == null) return;
            _onDispose = null;
            action();
        }
    }

    public sealed class SubscriptionBag : IDisposable
    {
        private List<Action> _items;
        private bool _disposed;

        /// <summary>当前未释放的订阅数（0 = 袋子干净）。</summary>
        public int Count => _items?.Count ?? 0;

        /// <summary>是否已释放（释放后 Add 抛 ObjectDisposedException）。</summary>
        public bool IsDisposed => _disposed;

        public void Add(Action unsubscribe)
        {
            if (unsubscribe == null) throw new ArgumentNullException(nameof(unsubscribe));
            if (_disposed) throw new ObjectDisposedException(nameof(SubscriptionBag));
            (_items ??= new List<Action>(4)).Add(unsubscribe);
        }

        /// <summary>直接收纳 <see cref="IDisposable"/> 订阅句柄。</summary>
        public void Add(IDisposable subscription)
        {
            if (subscription == null) throw new ArgumentNullException(nameof(subscription));
            Add(subscription.Dispose);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_items == null) return;

            var items = _items;
            _items = null;
            for (int i = items.Count - 1; i >= 0; i--)
            {
                try { items[i](); }
                catch (Exception e)
                {
                    Log.For("SubscriptionBag").Error("Dispose 单个 Subscribe 失败", e);
                }
            }
        }
    }
}
