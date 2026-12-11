using System;
using System.Collections;
using System.Collections.Generic;

namespace LiteFramework.UI.Mvvm
{
    /// <summary>标识列表的一次结构变更。</summary>
    public enum ListChangeKind
    {
        Add,
        Insert,
        RemoveAt,
        Replace,
        Clear,
        Reset
    }

    /// <summary>描述列表变更的位置以及适用的旧值和新值。</summary>
    public readonly struct ListChangeEvent<T>
    {
        internal ListChangeEvent(ListChangeKind kind, int index = -1, T oldValue = default, T newValue = default)
        {
            Kind = kind;
            Index = index;
            OldValue = oldValue;
            NewValue = newValue;
        }

        public ListChangeKind Kind { get; }
        public int Index { get; }
        public T OldValue { get; }
        public T NewValue { get; }
    }

    /// <summary>提供索引访问，并在列表变更提交后发送一次通知。</summary>
    public sealed class ObservableList<T> : IReadOnlyList<T>
    {
        private List<T> _items = new List<T>();

        public event Action<ListChangeEvent<T>> Changed;
        public int Count => _items.Count;
        public T this[int index] => _items[index];

        public void Add(T item)
        {
            int index = _items.Count;
            _items.Add(item);
            Changed?.Invoke(new ListChangeEvent<T>(ListChangeKind.Add, index, newValue: item));
        }

        public void Insert(int index, T item)
        {
            _items.Insert(index, item);
            Changed?.Invoke(new ListChangeEvent<T>(ListChangeKind.Insert, index, newValue: item));
        }

        public void RemoveAt(int index)
        {
            T oldValue = _items[index];
            _items.RemoveAt(index);
            Changed?.Invoke(new ListChangeEvent<T>(ListChangeKind.RemoveAt, index, oldValue));
        }

        public void Replace(int index, T item)
        {
            T oldValue = _items[index];
            _items[index] = item;
            Changed?.Invoke(new ListChangeEvent<T>(ListChangeKind.Replace, index, oldValue, item));
        }

        public void Clear()
        {
            if (_items.Count == 0) return;
            _items.Clear();
            Changed?.Invoke(new ListChangeEvent<T>(ListChangeKind.Clear));
        }

        public void Reset(IEnumerable<T> items)
        {
            _items = new List<T>(items);
            Changed?.Invoke(new ListChangeEvent<T>(ListChangeKind.Reset));
        }

        public List<T>.Enumerator GetEnumerator() => _items.GetEnumerator();
        IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
