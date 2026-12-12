using LiteFramework.Input.Core;
using UnityEngine;

namespace LiteFramework.Input.InputSystem
{
    /// <summary>将指针锁定模式映射到 Unity 光标状态。</summary>
    public sealed class UnityPointerLockDriver : IPointerLockDriver
    {
        public void Apply(PointerLockMode mode)
        {
            Cursor.lockState = mode == PointerLockMode.Locked ? CursorLockMode.Locked :
                mode == PointerLockMode.Confined ? CursorLockMode.Confined : CursorLockMode.None;
            Cursor.visible = mode != PointerLockMode.Locked;
        }
    }

    /// <summary>在应用重新获得焦点时恢复指针锁定状态。</summary>
    public sealed class PointerLockFocusWatcher : MonoBehaviour
    {
        private IPointerLockService _service;
        public void Initialize(IPointerLockService service) => _service = service;
        private void OnApplicationFocus(bool hasFocus) { if (hasFocus) _service?.Reapply(); }
    }
}
