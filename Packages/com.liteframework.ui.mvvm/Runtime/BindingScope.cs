using System;
using System.Collections.Generic;

namespace LiteFramework.UI.Mvvm
{
    /// <summary>以值类型条目保存解绑操作，并在释放时按注册的逆序执行。</summary>
    public sealed class BindingScope : IDisposable
    {
        private readonly List<Entry> _entries;
        private bool _disposed;

        public BindingScope(int capacity = 16) => _entries = new List<Entry>(capacity);

        public int Count => _entries.Count;

        public void Add(Action<object, object> release, object target, object argument = null)
        {
            ThrowIfDisposed();
            if (release == null) throw new ArgumentNullException(nameof(release));
            _entries.Add(new Entry(release, target, argument));
        }

        public void Add(IDisposable resource)
        {
            ThrowIfDisposed();
            if (resource == null) throw new ArgumentNullException(nameof(resource));
            _entries.Add(new Entry(null, resource, null));
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            List<Exception> failures = null;
            try
            {
                for (int i = _entries.Count - 1; i >= 0; i--)
                {
                    try { _entries[i].Release(); }
                    catch (Exception error) { (failures ??= new List<Exception>()).Add(error); }
                }
            }
            finally { _entries.Clear(); }

            if (failures != null) throw new AggregateException(failures);
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(BindingScope));
        }

        private readonly struct Entry
        {
            private readonly Action<object, object> _release;
            private readonly object _target;
            private readonly object _argument;

            public Entry(Action<object, object> release, object target, object argument)
            {
                _release = release;
                _target = target;
                _argument = argument;
            }

            public void Release()
            {
                if (_release == null) ((IDisposable)_target).Dispose();
                else _release(_target, _argument);
            }
        }
    }
}
