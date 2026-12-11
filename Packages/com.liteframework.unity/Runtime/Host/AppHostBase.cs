using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Boot;
using LiteFramework.Core.Clock;
using LiteFramework.Core.Scope;
using LiteFramework.Core.Threading;
using UnityEngine;

namespace LiteFramework.Unity.Host
{
    /// <summary>
    /// 为应用启动配置提供作用域以及启动和帧回调注册入口。
    /// </summary>
    public sealed class AppHostContext
    {
        internal AppHostContext(LifetimeScope lifetime) => Lifetime = lifetime;

        public LifetimeScope Lifetime { get; }
        internal List<IBootStep> BootSteps { get; } = new();
        internal List<ITickable> Tickables { get; } = new();
        internal List<ILateTickable> LateTickables { get; } = new();
        internal List<IFixedTickable> FixedTickables { get; } = new();

        public void AddBootStep(IBootStep step) => BootSteps.Add(step ?? throw new ArgumentNullException(nameof(step)));
        public void AddTickable(ITickable tickable) => Tickables.Add(tickable ?? throw new ArgumentNullException(nameof(tickable)));
        public void AddLateTickable(ILateTickable tickable) => LateTickables.Add(tickable ?? throw new ArgumentNullException(nameof(tickable)));
        public void AddFixedTickable(IFixedTickable tickable) => FixedTickables.Add(tickable ?? throw new ArgumentNullException(nameof(tickable)));
    }

    /// <summary>
    /// 组合应用启动、Unity 帧驱动和异步关闭流程。
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    public abstract class AppHostBase : MonoBehaviour
    {
        private LifetimeScope _lifetime;
        private AppHostContext _context;
        private Task _bootFinished;
        private Task _shutdownTask;

        public GameClock Clock { get; } = new();
        public MainThreadDispatcher Dispatcher { get; private set; }
        public bool IsStarted { get; private set; }
        public bool IsClosing => _shutdownTask != null;

        protected abstract void ConfigureBoot(AppHostContext context);

        protected virtual void Awake()
        {
            if (IsClosing || _lifetime != null) return;
            _lifetime = new LifetimeScope(GetType().Name);
            Dispatcher = _lifetime.Register(new MainThreadDispatcher(onError: error => Debug.LogException(error, this)));
            _context = new AppHostContext(_lifetime);

            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _bootFinished = completion.Task;
            _ = BootAsync(completion);
        }

        private async Task BootAsync(TaskCompletionSource<bool> completion)
        {
            bool failed = false;
            try
            {
                ConfigureBoot(_context);
                await new BootPipeline(_context.BootSteps).RunAsync(ct: _lifetime.Token);
                IsStarted = !IsClosing;
            }
            catch (OperationCanceledException) when (_lifetime.Token.IsCancellationRequested)
            {
                failed = true;
            }
            catch (Exception error)
            {
                Debug.LogException(error, this);
                failed = true;
            }
            finally
            {
                completion.SetResult(true);
                if (failed) _ = ShutdownAsync();
            }
        }

        protected virtual void Update()
        {
            if (Dispatcher == null || Dispatcher.IsDisposed) return;

            float delta = Time.unscaledDeltaTime;
            Clock.Tick(delta);
            Dispatcher.Tick(delta);
            if (!IsStarted) return;
            var tickables = _context.Tickables;
            for (int i = 0; i < tickables.Count && IsStarted; i++) tickables[i].Tick(delta);
        }

        protected virtual void LateUpdate()
        {
            if (!IsStarted) return;
            var tickables = _context.LateTickables;
            float delta = Time.unscaledDeltaTime;
            for (int i = 0; i < tickables.Count && IsStarted; i++) tickables[i].LateTick(delta);
        }

        protected virtual void FixedUpdate()
        {
            if (!IsStarted) return;
            var tickables = _context.FixedTickables;
            float delta = Time.fixedUnscaledDeltaTime;
            for (int i = 0; i < tickables.Count && IsStarted; i++) tickables[i].FixedTick(delta);
        }

        protected virtual void OnApplicationQuit() => _ = ShutdownAsync();
        protected virtual void OnDestroy() => _ = ShutdownAsync();

        public Task ShutdownAsync()
        {
            if (_shutdownTask != null) return _shutdownTask;
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _shutdownTask = completion.Task;
            IsStarted = false;
            _ = ShutdownCoreAsync(completion);
            return _shutdownTask;
        }

        private async Task ShutdownCoreAsync(TaskCompletionSource<bool> completion)
        {
            try
            {
                if (_lifetime == null) return;
                try { _lifetime.Cancel(); }
                catch (Exception error) { Debug.LogException(error, this); }
                await _bootFinished;
                await _lifetime.DisposeAsync();
                foreach (var failure in _lifetime.DisposeFailures) Debug.LogException(failure, this);
            }
            finally
            {
                _context = null;
                completion.SetResult(true);
            }
        }
    }
}
