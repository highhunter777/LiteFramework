using System;
using System.Collections.Generic;
using System.Threading;

namespace LiteFramework.Core.Scope
{
    /// <summary>
    /// 配置作用域中的服务绑定并解析绑定。
    /// </summary>
    public sealed class LifetimeScopeBuilder : IScopeResolver
    {
        private readonly LifetimeScope _scope;
        private readonly Dictionary<Type, Func<IScopeResolver, object>> _factories = new();
        private readonly Dictionary<Type, object> _instances = new();
        private readonly List<Type> _order = new();
        private readonly HashSet<Type> _resolving = new();
        private bool _building;
        private bool _closed;

        public LifetimeScopeBuilder(string name, LifetimeScope parent = null, CancellationToken externalCancellationToken = default)
        {
            _scope = new LifetimeScope(name, parent, externalCancellationToken);
        }

        public LifetimeScopeBuilder Add<T>(Func<IScopeResolver, T> factory) where T : class
        {
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            EnsureConfiguring();
            _factories.Add(typeof(T), resolver => factory(resolver));
            _order.Add(typeof(T));
            return this;
        }

        public LifetimeScopeBuilder AddInstance<T>(T instance, bool own = false) where T : class
        {
            if (instance == null) throw new ArgumentNullException(nameof(instance));
            EnsureConfiguring();
            if (_factories.ContainsKey(typeof(T))) throw new ArgumentException($"A factory for {typeof(T)} is already registered.");
            _instances.Add(typeof(T), instance);
            if (own) Own(instance);
            return this;
        }

        public LifetimeScopeBuilder Alias<TService, TImplementation>()
            where TService : class where TImplementation : class, TService => Add<TService>(r => r.Get<TImplementation>());

        public LifetimeScope Build() => Build<object>(_ => null, out _);

        public LifetimeScope Build<TEntry>(Func<IScopeResolver, TEntry> entryFactory, out TEntry entry)
        {
            if (entryFactory == null) throw new ArgumentNullException(nameof(entryFactory));
            EnsureConfiguring();
            _building = true;
            try
            {
                foreach (var type in _order) Resolve(type);
                entry = entryFactory(this);
                return _scope;
            }
            catch
            {
                _scope.Dispose();
                throw;
            }
            finally
            {
                _closed = true;
                _building = false;
                _factories.Clear();
                _instances.Clear();
                _order.Clear();
            }
        }

        T IScopeResolver.Get<T>()
        {
            if (_closed) throw new ObjectDisposedException(nameof(LifetimeScopeBuilder));
            if (!_building) throw new InvalidOperationException("Dependencies can only be resolved during composition.");
            return (T)Resolve(typeof(T));
        }

        private object Resolve(Type type)
        {
            if (_instances.TryGetValue(type, out var instance)) return instance;
            if (!_factories.TryGetValue(type, out var factory))
                throw new InvalidOperationException($"No factory is registered for {type}.");
            if (!_resolving.Add(type)) throw new InvalidOperationException($"Circular dependency for {type}.");
            try
            {
                instance = factory(this) ?? throw new InvalidOperationException($"The factory for {type} returned null.");
                Own(instance);
                _instances.Add(type, instance);
                return instance;
            }
            finally { _resolving.Remove(type); }
        }

        private void Own(object instance)
        {
            if (instance is IDisposable disposable) _scope.Register(disposable);
            else if (instance is IAsyncDisposable)
                throw new InvalidOperationException("Register asynchronous resources directly with a lifetime scope.");
        }

        private void EnsureConfiguring()
        {
            if (_closed) throw new ObjectDisposedException(nameof(LifetimeScopeBuilder));
            if (_building) throw new InvalidOperationException("Configuration is closed during composition.");
        }
    }
}
