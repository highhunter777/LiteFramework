using System;
using System.Collections.Generic;

namespace LiteFramework.Core.Pool
{
    /// <summary>
    /// 复用对象并跟踪其租借、归还与销毁。
    /// </summary>
    public sealed class ObjectPool<T> : IDisposable where T : class
    {
        private readonly Func<T> _create;
        private readonly Action<T> _onGet;
        private readonly Action<T> _onRelease;
        private readonly Action<T> _onDestroy;
        private readonly Func<T, bool> _validateOnAcquire;
        private readonly Stack<T> _idle;
        private readonly HashSet<T> _inUse;
        private readonly int _maxIdle;
        private bool _disposed;

        public ObjectPool(Func<T> create, Action<T> onGet = null, Action<T> onRelease = null,
            Action<T> onDestroy = null, int maxIdle = 64, Func<T, bool> validateOnAcquire = null,
            bool diagnoseDoubleRelease = false)
        {
            _create = create ?? throw new ArgumentNullException(nameof(create));
            if (maxIdle < 0) throw new ArgumentOutOfRangeException(nameof(maxIdle));
            _onGet = onGet;
            _onRelease = onRelease;
            _onDestroy = onDestroy;
            _validateOnAcquire = validateOnAcquire;
            _maxIdle = maxIdle;
            _idle = new Stack<T>(Math.Min(maxIdle, 16));
            if (diagnoseDoubleRelease) _inUse = new HashSet<T>(new ReferenceComparer());
        }

        public int UnusedCount => _idle.Count;

        public void Prewarm(int count)
        {
            ThrowIfDisposed();
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            int target = Math.Min(count, _maxIdle);
            while (_idle.Count < target) _idle.Push(Create());
        }

        public T Acquire()
        {
            ThrowIfDisposed();
            while (_idle.Count != 0)
            {
                T candidate = _idle.Pop();
                bool valid;
                try { valid = _validateOnAcquire?.Invoke(candidate) ?? true; }
                catch
                {
                    _onDestroy?.Invoke(candidate);
                    throw;
                }
                if (valid) return BeginRental(candidate);
                _onDestroy?.Invoke(candidate);
            }
            return BeginRental(Create());
        }

        public PooledObject<T> Rent() => new PooledObject<T>(this, Acquire());

        public void Release(T obj)
        {
            ThrowIfDisposed();
            Return(obj);
        }

        internal void ReturnRental(T obj)
        {
            if (_disposed) _onDestroy?.Invoke(obj);
            else Return(obj);
        }

        private void Return(T obj)
        {
            if (obj == null) throw new ArgumentNullException(nameof(obj));
            if (_inUse != null && !_inUse.Remove(obj))
                throw new InvalidOperationException("The object is not checked out from this pool.");

            try { _onRelease?.Invoke(obj); }
            catch
            {
                _onDestroy?.Invoke(obj);
                throw;
            }

            if (_disposed || _idle.Count >= _maxIdle) _onDestroy?.Invoke(obj);
            else _idle.Push(obj);
        }

        private T Create() => _create() ?? throw new InvalidOperationException("The pool factory returned null.");

        private T BeginRental(T obj)
        {
            if (_inUse != null && !_inUse.Add(obj))
                throw new InvalidOperationException("The factory returned an object already checked out.");
            try { _onGet?.Invoke(obj); }
            catch
            {
                _inUse?.Remove(obj);
                _onDestroy?.Invoke(obj);
                throw;
            }
            return obj;
        }

        public void Clear()
        {
            ThrowIfDisposed();
            ClearIdle();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _inUse?.Clear();
            ClearIdle();
        }

        private void ClearIdle()
        {
            List<Exception> failures = null;
            while (_idle.Count != 0)
            {
                T item = _idle.Pop();
                try { _onDestroy?.Invoke(item); }
                catch (Exception error) { (failures ??= new List<Exception>()).Add(error); }
            }
            if (failures != null) throw new AggregateException(failures);
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(ObjectPool<T>));
        }

        /// <summary>
        /// 以引用身份比较池对象。
        /// </summary>
        private sealed class ReferenceComparer : IEqualityComparer<T>
        {
            public bool Equals(T x, T y) => ReferenceEquals(x, y);
            public int GetHashCode(T obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
        }
    }
}
