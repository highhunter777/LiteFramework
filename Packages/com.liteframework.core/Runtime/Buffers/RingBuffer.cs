// Responsibility: Stores bounded sequential data with constant-time insertion and indexed access.
using System;
using System.Runtime.CompilerServices;

namespace LiteFramework.Core.Buffers
{
    /// <summary>
    /// M1.2 生产级最小实现：定长零 GC 环形缓冲区。
    /// 特点：
    /// 1. 单一连续数组 T[]，无动态扩容、无 GC、极致 CPU Cache 空间局部性；
    /// 2. 支持 O(1) 写入（满时自动覆盖最旧元素）、O(1) 逻辑索引 ref readonly 访问；
    /// 3. 提供结构体枚举器（foreach 0 B GC）与按时间戳二分查找相邻快照（直连阶段 4 弱网插值）；
    /// 4. Clear() 时对含引用类型清槽防止 Loitering 内存泄漏。
    /// </summary>
    public sealed class RingBuffer<T>
    {
        private readonly T[] _buffer;
        private int _head; // 逻辑索引 0（最旧元素）在物理数组中的下标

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

        /// <summary>
        /// O(1) 写入元素。缓冲区已满时自动覆盖最旧元素（逻辑索引 0）并推进头指针。
        /// </summary>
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

        /// <summary>
        /// O(1) 按逻辑索引返回只读引用（0 为最旧，Count - 1 为最新），避免大结构体拷贝。
        /// </summary>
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

        /// <summary>
        /// 清空缓冲区。若 T 为引用类型或包含引用字段，显式清槽防止 GC 无法回收旧对象。
        /// </summary>
        public void Clear()
        {
            if (Count > 0 && RuntimeHelpers.IsReferenceOrContainsReferences<T>())
            {
                Array.Clear(_buffer, 0, _buffer.Length);
            }

            _head = 0;
            Count = 0;
        }

        /// <summary>
        /// 按单调递增键（如时间戳）二分查找包围 targetKey 的相邻两个元素 [before, after]。
        /// 返回 true 表示成功找到包围区间（beforeKey &lt;= targetKey &lt;= afterKey）；
        /// 返回 false 表示样本不足（Count &lt; 2）或 targetKey 超出缓冲区时间范围。
        /// </summary>
        public bool TryFindBracket(double targetKey, Func<T, double> keySelector, out T before, out T after)
        {
            if (keySelector == null)
            {
                throw new ArgumentNullException(nameof(keySelector));
            }

            if (Count < 2)
            {
                before = default;
                after = default;
                return false;
            }

            double oldestKey = keySelector(GetRef(0));
            double newestKey = keySelector(GetRef(Count - 1));
            if (targetKey < oldestKey || targetKey > newestKey)
            {
                before = default;
                after = default;
                return false;
            }

            int low = 0;
            int high = Count - 1;
            while (low + 1 < high)
            {
                int mid = low + ((high - low) >> 1);
                double midKey = keySelector(GetRef(mid));
                if (midKey <= targetKey)
                {
                    low = mid;
                }
                else
                {
                    high = mid;
                }
            }

            before = GetRef(low);
            after = GetRef(high);
            return true;
        }

        public Enumerator GetEnumerator() => new Enumerator(this);

        /// <summary>值类型结构体枚举器，直接 foreach 遍历 0 B GC Alloc。</summary>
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
