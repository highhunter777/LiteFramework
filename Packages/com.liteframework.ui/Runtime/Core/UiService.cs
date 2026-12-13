using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Logging;
using LiteFramework.UI.Core.Contracts;

namespace LiteFramework.UI.Core
{
    /// <summary>串行管理窗口展示、缓存、输入锁与返回操作。</summary>
    public sealed class UiService : IUiNavigator
    {
        private readonly object _sync = new object();
        private readonly SemaphoreSlim _navigationGate = new SemaphoreSlim(1, 1);
        private readonly CancellationTokenSource _lifetime = new CancellationTokenSource();
        private readonly AsyncLocal<NavigationScope> _currentNavigation = new AsyncLocal<NavigationScope>();
        private readonly UiStackTracker _stack = new UiStackTracker();
        private readonly UiLruCache _cache;
        private readonly IUiWindowRegistry _registry;
        private readonly IUiViewBackend _backend;
        private readonly IUiWindowControllerFactory _controllerFactory;
        private readonly IUiLifecycleHook[] _hooks;
        private readonly ILogger _logger;
        private readonly List<BackRegistration> _backHandlers = new List<BackRegistration>();
        private volatile bool _disposed;
        private volatile bool _shutdownReady;
        private bool _shutdownComplete;
        private int _inputLocks;

        public UiService(IUiWindowRegistry registry, IUiViewBackend backend, int maxCachedWindows = 8,
            IUiWindowControllerFactory controllerFactory = null, IEnumerable<IUiLifecycleHook> lifecycleHooks = null,
            ILogger logger = null)
        {
            _registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _backend = backend ?? throw new ArgumentNullException(nameof(backend));
            _cache = new UiLruCache(maxCachedWindows);
            MaxCachedWindows = maxCachedWindows;
            _controllerFactory = controllerFactory;
            _hooks = lifecycleHooks?.ToArray() ?? Array.Empty<IUiLifecycleHook>();
            if (Array.Exists(_hooks, hook => hook == null)) throw new ArgumentException("钩子不能为空。", nameof(lifecycleHooks));
            _logger = logger;
        }

        public int MaxCachedWindows { get; }

        public ValueTask<UiWindowHandle> OpenAsync(string key, object args = null, CancellationToken ct = default)
        {
            ThrowIfDisposed();
            ValidateKey(key);
            return NavigateAsync(token => OpenWindowAsync(key, args, token), ct);
        }

        public ValueTask<bool> CloseAsync(UiWindowHandle handle, CancellationToken ct = default) =>
            NavigateAsync(token => CloseWindowAsync(_stack.FindTop(entry => entry.Context.Handle == handle), token), ct);

        public ValueTask<bool> CloseByKeyAsync(string key, CancellationToken ct = default)
        {
            ThrowIfDisposed();
            ValidateKey(key);
            return NavigateAsync(token => CloseWindowAsync(_stack.FindTop(entry => entry.Descriptor.Key == key), token), ct);
        }

        /// <summary>按从顶到底的顺序关闭指定键的所有窗口实例。</summary>
        public ValueTask<int> CloseAllByKeyAsync(string key, CancellationToken ct = default)
        {
            ThrowIfDisposed();
            ValidateKey(key);
            return NavigateAsync(token => CloseMatchingAsync(entry => entry.Descriptor.Key == key, token), ct);
        }

        public ValueTask<bool> CloseTopAsync(CancellationToken ct = default) =>
            NavigateAsync(token => CloseWindowAsync(_stack.FindTop(_ => true), token), ct);

        public ValueTask<int> CloseLayerAsync(UiLayer layer, CancellationToken ct = default)
        {
            ThrowIfDisposed();
            if (!Enum.IsDefined(typeof(UiLayer), layer)) throw new ArgumentOutOfRangeException(nameof(layer));
            return NavigateAsync(token => CloseMatchingAsync(entry => entry.Descriptor.Layer == layer, token), ct);
        }

        public ValueTask<int> CloseAllAsync(CancellationToken ct = default) =>
            NavigateAsync(token => CloseMatchingAsync(_ => true, token), ct);

        public IDisposable AcquireInputLock()
        {
            lock (_sync)
            {
                ThrowIfDisposed();
                if (_inputLocks == 0) _backend.SetGlobalInputBlocked(true);
                _inputLocks++;
                return new ReleaseToken(ReleaseInputLock);
            }
        }

        public IDisposable RegisterBackHandler(IBackHandler handler)
        {
            lock (_sync)
            {
                ThrowIfDisposed();
                if (handler == null) throw new ArgumentNullException(nameof(handler));
                var registration = new BackRegistration(handler);
                int index = _backHandlers.FindIndex(current => current.Priority < registration.Priority);
                _backHandlers.Insert(index < 0 ? _backHandlers.Count : index, registration);
                return new ReleaseToken(() =>
                {
                    lock (_sync) _backHandlers.Remove(registration);
                });
            }
        }

        public async ValueTask<bool> TryHandleBackAsync(CancellationToken ct = default)
        {
            BackRegistration[] handlers;
            CancellationTokenSource operation;
            lock (_sync)
            {
                ThrowIfDisposed();
                ct.ThrowIfCancellationRequested();
                if (_inputLocks > 0) return true;
                handlers = _backHandlers.ToArray();
                operation = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
            }

            using (operation)
            {
                foreach (BackRegistration registration in handlers)
                {
                    operation.Token.ThrowIfCancellationRequested();
                    if (await registration.Handler.OnBackAsync(operation.Token)) return true;
                }

                return await CloseTopAsync(operation.Token);
            }
        }

        public void ClearCache()
        {
            lock (_sync)
            {
                ThrowIfDisposed();
                DestroyCachedViews();
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed) return;
                _disposed = true;
            }

            try
            {
                _lifetime.Cancel();
            }
            finally
            {
                _shutdownReady = true;
                TryFinishDisposal();
            }
        }

        private async ValueTask<T> NavigateAsync<T>(Func<CancellationToken, ValueTask<T>> action, CancellationToken ct)
        {
            CancellationTokenSource operation;
            lock (_sync)
            {
                ThrowIfDisposed();
                if (_currentNavigation.Value?.Active == true)
                    throw new InvalidOperationException("导航回调不能等待同一服务的嵌套导航。");
                operation = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
            }

            using (operation)
            {
                await _navigationGate.WaitAsync(operation.Token);
                var scope = new NavigationScope();
                _currentNavigation.Value = scope;
                try
                {
                    ThrowIfDisposed();
                    return await action(operation.Token);
                }
                finally
                {
                    scope.Active = false;
                    _currentNavigation.Value = null;
                    _navigationGate.Release();
                    if (_shutdownReady) TryFinishDisposal();
                }
            }
        }

        private async ValueTask<UiWindowHandle> OpenWindowAsync(string key, object args, CancellationToken ct)
        {
            if (!_registry.TryGet(key, out UiWindowDescriptor descriptor))
            {
                Warn(UiErrorCodes.WindowNotRegistered.Value, $"未注册窗口：{key}。");
                return default;
            }

            if (!descriptor.AllowMultiple)
            {
                UiWindowEntry existing = _stack.FindTop(entry => entry.Descriptor.Key == key);
                if (existing != null) return existing.Context.Handle;
            }

            using IDisposable input = AcquireInputLock();
            UiWindowEntry entry;
            lock (_sync) entry = _cache.Take(descriptor);
            if (entry == null)
            {
                IUiViewInstance view = await _backend.CreateViewAsync(descriptor, ct);
                if (view == null)
                {
                    Warn(UiErrorCodes.InvalidView.Value, $"无法创建窗口视图：{descriptor.AssetKey}。");
                    return default;
                }

                entry = new UiWindowEntry(descriptor, view);
            }

            bool opened = false;
            try
            {
                ct.ThrowIfCancellationRequested();
                entry.DisplayCancellation = new CancellationTokenSource();
                var handle = new UiWindowHandle(entry.Id, key, ++entry.DisplayGeneration);
                var context = new UiWindowContext(handle, descriptor, this, entry.DisplayCancellation.Token);
                entry.Context = context;
                foreach (IUiLifecycleHook hook in _hooks) await hook.OnBeforeOpen(context, ct);
                entry.Controller = _controllerFactory?.Create(context, entry.View);
                if (entry.Controller != null) await entry.Controller.OnOpenAsync(context, args, ct);
                ct.ThrowIfCancellationRequested();

                var changes = new List<(UiWindowEntry Entry, UiTransitionPhase Phase)>();
                _stack.Add(entry);
                _stack.Apply(entry, changes);
                await entry.View.PlayTransitionAsync(UiTransitionPhase.Enter, ct);
                await PlayVisibilityTransitionsAsync(changes, ct);
                foreach (IUiLifecycleHook hook in _hooks) await hook.OnAfterOpen(context, ct);

                ct.ThrowIfCancellationRequested();
                _stack.Apply(null, null);
                opened = true;
                return handle;
            }
            finally
            {
                if (!opened)
                {
                    _stack.Remove(entry);
                    try { Retire(entry, false); }
                    finally { _stack.Apply(null, null); }
                }
            }
        }

        private async ValueTask<bool> CloseWindowAsync(UiWindowEntry entry, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (entry == null) return false;

            using IDisposable input = AcquireInputLock();
            UiWindowContext context = entry.Context;
            foreach (IUiLifecycleHook hook in _hooks) await hook.OnBeforeClose(context, ct);
            ct.ThrowIfCancellationRequested();

            entry.View.SetInteractable(false);
            var changes = new List<(UiWindowEntry Entry, UiTransitionPhase Phase)>();
            try
            {
                if (!entry.Occluded) await entry.View.PlayTransitionAsync(UiTransitionPhase.Exit, ct);
            }
            finally
            {
                _stack.Remove(entry);
                try
                {
                    entry.DisplayCancellation.Cancel();
                    if (entry.Controller != null) await entry.Controller.OnCloseAsync(context, CancellationToken.None);
                }
                finally
                {
                    try { Retire(entry, !_disposed); }
                    finally { _stack.Apply(null, changes); }
                }
                foreach (IUiLifecycleHook hook in _hooks)
                    await hook.OnAfterClose(context, CancellationToken.None);
            }

            await PlayVisibilityTransitionsAsync(changes, ct);
            ct.ThrowIfCancellationRequested();
            return true;
        }

        private async ValueTask<int> CloseMatchingAsync(Predicate<UiWindowEntry> match, CancellationToken ct)
        {
            int count = 0;
            while (await CloseWindowAsync(_stack.FindTop(match), ct)) count++;
            return count;
        }

        private static async ValueTask PlayVisibilityTransitionsAsync(
            List<(UiWindowEntry Entry, UiTransitionPhase Phase)> changes, CancellationToken ct)
        {
            foreach (var change in changes)
                await change.Entry.View.PlayTransitionAsync(change.Phase, ct);
        }

        private void Retire(UiWindowEntry entry, bool cache)
        {
            bool reusable = false;
            try
            {
                try { entry.DisplayCancellation?.Cancel(); }
                finally
                {
                    entry.DisplayCancellation?.Dispose();
                    entry.DisplayCancellation = null;
                    entry.Context = null;
                    entry.Controller?.Dispose();
                    entry.Controller = null;
                }

                entry.View.SetVisible(false, false);
                entry.View.SetInteractable(false);
                reusable = cache && entry.Descriptor.CachePolicy == UiCachePolicy.Lru;
            }
            finally
            {
                UiWindowEntry evicted = entry;
                if (reusable)
                {
                    lock (_sync)
                    {
                        if (!_disposed) evicted = _cache.Store(entry);
                    }
                }

                if (evicted != null) _backend.DestroyView(evicted.View);
            }
        }

        private void ReleaseInputLock()
        {
            lock (_sync)
            {
                if (_disposed) return;
                if (--_inputLocks == 0) _backend.SetGlobalInputBlocked(false);
            }
        }

        private void TryFinishDisposal()
        {
            if (!_navigationGate.Wait(0)) return;
            try
            {
                if (_shutdownComplete) return;
                _shutdownComplete = true;

                var errors = new List<Exception>();
                while (_stack.Count > 0)
                {
                    UiWindowEntry entry = _stack.FindTop(_ => true);
                    _stack.Remove(entry);
                    try { Retire(entry, false); }
                    catch (Exception error) { errors.Add(error); }
                }

                lock (_sync)
                {
                    DestroyCachedViews(errors);
                    _backHandlers.Clear();
                    if (_inputLocks > 0)
                    {
                        try { _backend.SetGlobalInputBlocked(false); }
                        catch (Exception error) { errors.Add(error); }
                        _inputLocks = 0;
                    }
                    _lifetime.Dispose();
                }

                if (errors.Count > 0) throw new AggregateException(errors);
            }
            finally { _navigationGate.Release(); }
        }

        private void DestroyCachedViews(List<Exception> errors = null)
        {
            bool reportErrors = errors == null;
            UiWindowEntry entry;
            while ((entry = _cache.RemoveOldest()) != null)
            {
                try { _backend.DestroyView(entry.View); }
                catch (Exception error)
                {
                    errors ??= new List<Exception>();
                    errors.Add(error);
                }
            }

            if (reportErrors && errors != null) throw new AggregateException(errors);
        }

        private void Warn(string code, string message)
        {
            string diagnostic = $"[{code}] {message}";
            if (_logger == null) System.Diagnostics.Trace.TraceWarning(diagnostic);
            else if (_logger.IsEnabled(LogLevel.Warning)) _logger.Write(LogLevel.Warning, diagnostic);
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UiService));
        }

        private static void ValidateKey(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("窗口键不能为空。", nameof(key));
        }

        /// <summary>标记导航回调所属的活动门控区间。</summary>
        private sealed class NavigationScope
        {
            public volatile bool Active = true;
        }

        /// <summary>保存返回键处理器和注册时的优先级。</summary>
        private sealed class BackRegistration
        {
            public BackRegistration(IBackHandler handler)
            {
                Handler = handler;
                Priority = handler.Priority;
            }

            public readonly IBackHandler Handler;
            public readonly int Priority;
        }

        /// <summary>保证输入锁或注册只释放一次。</summary>
        private sealed class ReleaseToken : IDisposable
        {
            private Action _release;

            public ReleaseToken(Action release) => _release = release;
            public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
        }
    }
}
