using System;
using System.Threading.Tasks;
using LiteFramework.Core.Logging;
using LiteFramework.Input.Core;
using LiteFramework.UI.Core.Contracts;
using UnityEngine.InputSystem;

namespace LiteFramework.Input.UiBridge
{
    /// <summary>将未被拦截的返回动作转发给界面导航器。</summary>
    public sealed class InputSystemBackBridge : IDisposable
    {
        private readonly InputAction _action;
        private readonly InputBlocker _blocker;
        private readonly IUiNavigator _navigator;
        private readonly ILogger _logger;
        private bool _disposed;

        public InputSystemBackBridge(InputAction action, InputBlocker blocker, IUiNavigator navigator, ILogger logger = null)
        {
            _action = action ?? throw new ArgumentNullException(nameof(action));
            _blocker = blocker ?? throw new ArgumentNullException(nameof(blocker));
            _navigator = navigator ?? throw new ArgumentNullException(nameof(navigator));
            _logger = logger;
            _action.performed += OnPerformed;
        }

        private void OnPerformed(InputAction.CallbackContext context)
        {
            if (!_disposed) _ = HandleBackAsync();
        }

        private async Task HandleBackAsync()
        {
            try
            {
                if (!_blocker.Evaluate()) await _navigator.TryHandleBackAsync();
            }
            catch (Exception error)
            {
                try
                {
                    if (_logger == null) UnityEngine.Debug.LogException(error);
                    else _logger.Write(LogLevel.Error, "处理界面返回操作失败。", error);
                }
                catch (Exception) { }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _action.performed -= OnPerformed;
        }
    }
}
