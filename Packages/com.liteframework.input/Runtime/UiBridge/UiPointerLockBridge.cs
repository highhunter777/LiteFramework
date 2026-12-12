using System;
using LiteFramework.Input.Core;

namespace LiteFramework.Input.UiBridge
{
    /// <summary>为界面模态生命周期提供指针临时解锁租约。</summary>
    public sealed class UiPointerLockBridge
    {
        private readonly IPointerLockService _pointerLock;
        public UiPointerLockBridge(IPointerLockService pointerLock) => _pointerLock = pointerLock ?? throw new ArgumentNullException(nameof(pointerLock));
        public IDisposable AcquireModalScope(string reason = "UI modal") => _pointerLock.PushUnlockScope(reason);
    }
}
