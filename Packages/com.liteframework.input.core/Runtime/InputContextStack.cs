using System;
using System.Collections.Generic;

namespace LiteFramework.Input.Core
{
    /// <summary>维护可乱序释放的输入上下文栈。</summary>
    public sealed class InputContextStack
    {
        private sealed class Entry { public string Name; }
        private readonly List<Entry> _entries = new List<Entry>();
        public string ActiveContext => _entries.Count == 0 ? null : _entries[_entries.Count - 1].Name;
        public int Depth => _entries.Count;
        public event Action<string> ActiveContextChanged;
        public IDisposable PushContext(string mapName)
        {
            if (string.IsNullOrWhiteSpace(mapName)) throw new ArgumentException("上下文名称不能为空。", nameof(mapName));
            string previous = ActiveContext;
            var entry = new Entry { Name = mapName };
            _entries.Add(entry);
            try { NotifyIfChanged(previous); }
            catch
            {
                _entries.Remove(entry);
                throw;
            }
            return new Token(this, entry);
        }
        private void Remove(Entry entry)
        {
            string previous = ActiveContext;
            if (!_entries.Remove(entry)) return;
            NotifyIfChanged(previous);
        }
        private void NotifyIfChanged(string previous)
        {
            string current = ActiveContext;
            if (!string.Equals(previous, current, StringComparison.Ordinal)) ActiveContextChanged?.Invoke(current);
        }
        private sealed class Token : IDisposable
        {
            private InputContextStack _owner;
            private readonly Entry _entry;
            public Token(InputContextStack owner, Entry entry) { _owner = owner; _entry = entry; }
            public void Dispose()
            {
                System.Threading.Interlocked.Exchange(ref _owner, null)?.Remove(_entry);
            }
        }
    }
}
