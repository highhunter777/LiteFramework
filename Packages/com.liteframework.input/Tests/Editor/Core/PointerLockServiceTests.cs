using System;
using NUnit.Framework;

namespace LiteFramework.Input.Core.Tests
{
    /// <summary>验证指针解锁租约栈与默认模式恢复。</summary>
    public sealed class PointerLockServiceTests
    {
        [Test]
        public void NestedScopesRestoreCurrentDefaultAndReleaseIsIdempotent()
        {
            var driver = new Driver();
            var service = new PointerLockService(driver, PointerLockMode.Locked);
            IDisposable first = service.PushUnlockScope("first");
            IDisposable second = service.PushUnlockScope("second");
            Assert.That(service.ActiveUnlockCount, Is.EqualTo(2));
            service.SetDefaultMode(PointerLockMode.Confined);
            first.Dispose(); first.Dispose();
            Assert.That(service.EffectiveMode, Is.EqualTo(PointerLockMode.Unlocked));
            second.Dispose();
            Assert.That(service.EffectiveMode, Is.EqualTo(PointerLockMode.Confined));
            PointerLockMode before = driver.Last;
            service.Reapply();
            Assert.That(driver.Last, Is.EqualTo(before));
        }
        private sealed class Driver : IPointerLockDriver { public PointerLockMode Last; public void Apply(PointerLockMode mode) => Last = mode; }
    }
}
