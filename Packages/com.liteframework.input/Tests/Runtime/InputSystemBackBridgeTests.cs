using System;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Input.Core;
using LiteFramework.UI.Core;
using LiteFramework.UI.Core.Contracts;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace LiteFramework.Input.UiBridge.PlayModeTests
{
    /// <summary>通过虚拟输入事件验证返回键和界面导航的联动。</summary>
    public sealed class InputSystemBackBridgeTests
    {
        [UnityTest]
        public IEnumerator PerformedRespectsBlockingAndUnsubscribesOnDispose()
        {
            Gamepad gamepad = UnityEngine.InputSystem.InputSystem.AddDevice<Gamepad>();
            try
            {
                using var action = new InputAction("Back", InputActionType.Button, "<Gamepad>/buttonEast");
                var blocker = new InputBlocker();
                using var navigator = new UiService(new UiWindowRegistry(), new Backend());
                var handler = new BackHandler();
                using var registration = navigator.RegisterBackHandler(handler);
                using var bridge = new InputSystemBackBridge(action, blocker, navigator);
                action.Enable();

                using (blocker.AcquireBlock(new InputBlockerKey("modal")))
                    PressBack(gamepad);
                Assert.That(handler.Calls, Is.Zero);

                PressBack(gamepad);
                Assert.That(handler.Calls, Is.EqualTo(1));

                handler.Fail = true;
                LogAssert.Expect(LogType.Exception, "InvalidOperationException: 返回处理失败");
                PressBack(gamepad);
                Assert.That(handler.Calls, Is.EqualTo(2));

                bridge.Dispose();
                PressBack(gamepad);
                Assert.That(handler.Calls, Is.EqualTo(2));
            }
            finally { UnityEngine.InputSystem.InputSystem.RemoveDevice(gamepad); }
            yield return null;
        }

        private static void PressBack(Gamepad gamepad)
        {
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(gamepad, new GamepadState().WithButton(GamepadButton.East));
            UnityEngine.InputSystem.InputSystem.Update();
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(gamepad, new GamepadState());
            UnityEngine.InputSystem.InputSystem.Update();
        }

        private sealed class BackHandler : IBackHandler
        {
            public int Calls;
            public bool Fail;
            public int Priority => 0;
            public ValueTask<bool> OnBackAsync(CancellationToken ct)
            {
                Calls++;
                return Fail
                    ? new ValueTask<bool>(Task.FromException<bool>(new InvalidOperationException("返回处理失败")))
                    : new ValueTask<bool>(true);
            }
        }

        private sealed class Backend : IUiViewBackend
        {
            public ValueTask<IUiViewInstance> CreateViewAsync(UiWindowDescriptor descriptor, CancellationToken ct) =>
                throw new NotSupportedException();
            public void DestroyView(IUiViewInstance view) { }
            public void SetGlobalInputBlocked(bool blocked) { }
        }
    }
}
