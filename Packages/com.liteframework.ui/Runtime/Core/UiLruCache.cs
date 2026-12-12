using System;
using System.Collections.Generic;
using LiteFramework.UI.Core.Contracts;

namespace LiteFramework.UI.Core
{
    /// <summary>保留最近关闭的视图，并按关闭顺序淘汰超出容量的视图。</summary>
    internal sealed class UiLruCache
    {
        private readonly LinkedList<UiWindowEntry> _entries = new LinkedList<UiWindowEntry>();
        private readonly int _capacity;

        public UiLruCache(int capacity)
        {
            if (capacity < 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _capacity = capacity;
        }

        public UiWindowEntry Take(UiWindowDescriptor descriptor)
        {
            for (LinkedListNode<UiWindowEntry> node = _entries.Last; node != null; node = node.Previous)
            {
                if (node.Value.Descriptor != descriptor) continue;
                _entries.Remove(node);
                return node.Value;
            }

            return null;
        }

        public UiWindowEntry Store(UiWindowEntry entry)
        {
            if (_capacity == 0) return entry;
            _entries.AddLast(entry);
            return _entries.Count > _capacity ? RemoveOldest() : null;
        }

        public UiWindowEntry RemoveOldest()
        {
            if (_entries.First == null) return null;
            UiWindowEntry entry = _entries.First.Value;
            _entries.RemoveFirst();
            return entry;
        }
    }
}
