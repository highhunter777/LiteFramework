using System;
using System.Collections.Generic;

namespace LiteFramework.Input.Core
{
    /// <summary>描述平台指针锁定状态。</summary>
    public enum PointerLockMode { Unlocked, Locked, Confined }

    /// <summary>驱动平台指针锁定状态。</summary>
    public interface IPointerLockDriver { void Apply(PointerLockMode mode); }

    /// <summary>管理默认指针模式与临时解锁租约。</summary>
    public interface IPointerLockService
    {
        PointerLockMode DefaultMode { get; }
        PointerLockMode EffectiveMode { get; }
        int ActiveUnlockCount { get; }
        void SetDefaultMode(PointerLockMode mode);
        IDisposable PushUnlockScope(string reason = null);
        void Reapply();
    }

    /// <summary>以可嵌套租约管理指针解锁状态。</summary>
    public sealed class PointerLockService : IPointerLockService
    {
        private readonly IPointerLockDriver _driver;
        private readonly HashSet<long> _leases = new();
        private long _nextId;
        private PointerLockMode _defaultMode;
        public PointerLockService(IPointerLockDriver driver, PointerLockMode defaultMode = PointerLockMode.Locked)
        { _driver = driver ?? throw new ArgumentNullException(nameof(driver)); ValidateMode(defaultMode); _defaultMode = defaultMode; Apply(); }
        public PointerLockMode DefaultMode => _defaultMode;
        public PointerLockMode EffectiveMode => _leases.Count == 0 ? _defaultMode : PointerLockMode.Unlocked;
        public int ActiveUnlockCount => _leases.Count;
        public void SetDefaultMode(PointerLockMode mode) { ValidateMode(mode); _defaultMode = mode; Apply(); }
        public IDisposable PushUnlockScope(string reason = null)
        { long id = ++_nextId; _leases.Add(id); Apply(); return new UnlockLease(this, id); }
        public void Reapply() => Apply();
        private void Release(long id) { if (_leases.Remove(id)) Apply(); }
        private void Apply() => _driver.Apply(EffectiveMode);
        private static void ValidateMode(PointerLockMode mode)
        { if (mode != PointerLockMode.Unlocked && mode != PointerLockMode.Locked && mode != PointerLockMode.Confined) throw new ArgumentOutOfRangeException(nameof(mode)); }
        /// <summary>封装可重复释放的解锁租约。</summary>
        private sealed class UnlockLease : IDisposable
        {
            private PointerLockService _owner;
            private readonly long _id;
            public UnlockLease(PointerLockService owner, long id) { _owner = owner; _id = id; }
            public void Dispose() { PointerLockService owner = _owner; _owner = null; owner?.Release(_id); }
        }
    }
}
