using System;
using System.Runtime.CompilerServices;

namespace LiteFramework.Core.Buffers
{
    /// <summary>
    /// 保存固定容量的顺序数据。
    /// </summary>
    public sealed class RingBuffer<T>
    {
        private readonly T[] _buffer;
        private int _head;

        public int Capacity => _buffer.Length;
        public int Count { get; private set; }
        public bool IsEmpty => Count == 0;
        public bool IsFull => Count == _buffer.Length;

        public RingBuffer(int capacity)
        {
            if (capacity <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(capacity), "capacity must be > 0.");
            }

            _buffer = new T[capacity];
            _head = 0;
            Count = 0;
        }

        public void Push(in T item)
        {
            if (Count < _buffer.Length)
            {
                int writeIndex = (_head + Count) % _buffer.Length;
                _buffer[writeIndex] = item;
                Count++;
            }
            else
            {
                _buffer[_head] = item;
                _head = (_head + 1) % _buffer.Length;
            }
        }

        public ref readonly T GetRef(int logicalIndex)
        {
            if ((uint)logicalIndex >= (uint)Count)
            {
                throw new ArgumentOutOfRangeException(nameof(logicalIndex));
            }

            int physicalIndex = (_head + logicalIndex) % _buffer.Length;
            return ref _buffer[physicalIndex];
        }

        public T this[int logicalIndex] => GetRef(logicalIndex);

        public ref readonly T Oldest()
        {
            if (Count == 0)
            {
                throw new InvalidOperationException("RingBuffer is empty.");
            }

            return ref _buffer[_head];
        }

        public ref readonly T Newest()
        {
            if (Count == 0)
            {
                throw new InvalidOperationException("RingBuffer is empty.");
            }

            int physicalIndex = (_head + Count - 1) % _buffer.Length;
            return ref _buffer[physicalIndex];
        }

        public void Clear()
        {
            if (Count > 0 && RuntimeHelpers.IsReferenceOrContainsReferences<T>())
            {
                Array.Clear(_buffer, 0, Count);
            }

            _head = 0;
            Count = 0;
        }

        public void CopyTo(Span<T> destination)
        {
            if (destination.Length < Count)
                throw new ArgumentException("The destination is too small.", nameof(destination));

            int first = Math.Min(Count, Capacity - _head);
            _buffer.AsSpan(_head, first).CopyTo(destination);
            _buffer.AsSpan(0, Count - first).CopyTo(destination.Slice(first));
        }

        public Enumerator GetEnumerator() => new Enumerator(this);

        /// <summary>
        /// 按缓冲区中的逻辑顺序遍历元素。
        /// </summary>
        public struct Enumerator
        {
            private readonly RingBuffer<T> _owner;
            private int _index;

            internal Enumerator(RingBuffer<T> owner)
            {
                _owner = owner;
                _index = -1;
            }

            public bool MoveNext()
            {
                int next = _index + 1;
                if (next < _owner.Count)
                {
                    _index = next;
                    return true;
                }

                return false;
            }

            public ref readonly T Current => ref _owner.GetRef(_index);
        }
    }
}
