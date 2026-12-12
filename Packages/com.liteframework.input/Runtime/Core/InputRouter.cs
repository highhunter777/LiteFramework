using System;
using LiteFramework.Input.Core.Contracts;

namespace LiteFramework.Input.Core
{
    /// <summary>在刷新时将上下文及拦截状态应用到动作映射。</summary>
    public sealed class InputRouter : IDisposable
    {
        private readonly InputContextStack _contexts;
        private readonly InputBlocker _blocker;
        private readonly IInputActionMapDriver _driver;
        private string _applied;
        private bool _disposed;
        private bool _initialized;
        public InputRouter(InputContextStack contexts, InputBlocker blocker, IInputActionMapDriver driver)
        {
            _contexts = contexts ?? throw new ArgumentNullException(nameof(contexts));
            _blocker = blocker ?? throw new ArgumentNullException(nameof(blocker));
            _driver = driver ?? throw new ArgumentNullException(nameof(driver));
        }
        public void Refresh()
        {
            ThrowIfDisposed();
            string active = _blocker.Evaluate() ? null : _contexts.ActiveContext;
            if (_initialized && string.Equals(_applied, active, StringComparison.Ordinal)) return;
            if (active == null) _driver.DisableAll();
            else _driver.SetActiveMap(active);
            _applied = active;
            _initialized = true;
        }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (!_initialized || _applied != null) _driver.DisableAll();
        }
        private void ThrowIfDisposed() { if (_disposed) throw new ObjectDisposedException(nameof(InputRouter)); }
    }

}
