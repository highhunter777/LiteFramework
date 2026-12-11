using System;

namespace LiteFramework.Core.Pool
{
    /// <summary>
    /// 持有池对象租约，释放时将对象归还。
    /// </summary>
    public readonly struct PooledObject<T> : IDisposable where T : class
    {
        private readonly Rental _rental;

        internal PooledObject(ObjectPool<T> pool, T value) => _rental = new Rental(pool, value);

        public T Value => _rental?.Value ?? throw new ObjectDisposedException(nameof(PooledObject<T>));

        public void Dispose() => _rental?.Dispose();

        /// <summary>
        /// 在租约副本之间共享同一次归还操作。
        /// </summary>
        private sealed class Rental
        {
            private readonly ObjectPool<T> _pool;
            public T Value { get; private set; }

            public Rental(ObjectPool<T> pool, T value) { _pool = pool; Value = value; }

            public void Dispose()
            {
                T obj = Value;
                if (obj == null) return;
                Value = null;
                _pool.ReturnRental(obj);
            }
        }
    }
}
