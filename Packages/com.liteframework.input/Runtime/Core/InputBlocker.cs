using System;
using System.Collections.Generic;

namespace LiteFramework.Input.Core
{
    /// <summary>标识输入拦截规则。</summary>
    public readonly struct InputBlockerKey : IEquatable<InputBlockerKey>
    {
        public InputBlockerKey(string name, string reason = null)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("拦截器名称不能为空。", nameof(name));
            Name = name;
            Reason = reason ?? string.Empty;
        }
        public string Name { get; }
        public string Reason { get; }
        public bool Equals(InputBlockerKey other) => string.Equals(Name, other.Name, StringComparison.Ordinal);
        public override bool Equals(object obj) => obj is InputBlockerKey other && Equals(other);
        public override int GetHashCode() => Name == null ? 0 : StringComparer.Ordinal.GetHashCode(Name);
        public override string ToString() => Name ?? string.Empty;
    }

    /// <summary>按注册顺序求值输入拦截条件并提供令牌锁。</summary>
    public sealed class InputBlocker
    {
        private sealed class Entry
        {
            public InputBlockerKey Key;
            public Func<bool> Condition;
            public int Locks;
        }
        private readonly List<Entry> _entries;
        private readonly Dictionary<string, Entry> _byName;
        private readonly int _capacity;
        public InputBlocker(int capacity = 32)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _capacity = capacity;
            _entries = new List<Entry>(capacity);
            _byName = new Dictionary<string, Entry>(StringComparer.Ordinal);
        }
        public bool IsBlocked => BlockedBy.HasValue;
        public InputBlockerKey? BlockedBy { get; private set; }
        public int Count => _entries.Count;
        public IDisposable RegisterCondition(InputBlockerKey key, Func<bool> isBlocking)
        {
            if (isBlocking == null) throw new ArgumentNullException(nameof(isBlocking));
            ValidateKey(key);
            if (_byName.ContainsKey(key.Name)) throw new InvalidOperationException("输入拦截器名称重复：" + key.Name);
            Entry entry = Add(key);
            entry.Condition = isBlocking;
            return new ActionToken(() =>
            {
                entry.Condition = null;
                RemoveIfUnused(entry);
            });
        }
        public IDisposable AcquireBlock(InputBlockerKey key)
        {
            ValidateKey(key);
            if (!_byName.TryGetValue(key.Name, out Entry entry)) entry = Add(key);
            checked { entry.Locks++; }
            return new ActionToken(() =>
            {
                entry.Locks--;
                RemoveIfUnused(entry);
            });
        }
        public bool Evaluate()
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry entry = _entries[i];
                if (entry.Locks > 0 || entry.Condition?.Invoke() == true)
                {
                    BlockedBy = entry.Key;
                    return true;
                }
            }
            BlockedBy = null;
            return false;
        }
        public void Clear()
        {
            _entries.Clear();
            _byName.Clear();
            BlockedBy = null;
        }
        private Entry Add(InputBlockerKey key)
        {
            if (_entries.Count >= _capacity) throw new InvalidOperationException("输入拦截器已达到容量上限。");
            var entry = new Entry { Key = key };
            _entries.Add(entry);
            _byName.Add(key.Name, entry);
            return entry;
        }
        private static void ValidateKey(InputBlockerKey key)
        {
            if (key.Name == null) throw new ArgumentException("拦截器名称不能为空。", nameof(key));
        }
        private void RemoveIfUnused(Entry entry)
        {
            if (entry.Condition != null || entry.Locks != 0 || !_entries.Remove(entry)) return;
            _byName.Remove(entry.Key.Name);
        }
        private sealed class ActionToken : IDisposable
        {
            private Action _release;
            public ActionToken(Action release) => _release = release;
            public void Dispose() => System.Threading.Interlocked.Exchange(ref _release, null)?.Invoke();
        }
    }
}
