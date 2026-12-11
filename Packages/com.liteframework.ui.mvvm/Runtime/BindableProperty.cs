using System;
using System.Collections.Generic;

namespace LiteFramework.UI.Mvvm
{
    /// <summary>提供属性的只读值和变更订阅。</summary>
    public interface IReadOnlyBindable<T>
    {
        T Value { get; }
        void Bind(Action<T> listener, BindingScope scope = null, bool invokeImmediately = true);
        void Unbind(Action<T> listener);
    }

    /// <summary>在值发生变化时同步派发通知，并支持在派发期间解绑。</summary>
    public sealed class BindableProperty<T> : IReadOnlyBindable<T>
    {
        private static readonly Action<object, object> ReleaseBinding = (target, argument) =>
            ((BindableProperty<T>)target).RemoveBinding((Subscription)argument);

        private readonly List<Subscription> _listeners = new List<Subscription>(4);
        private T _value;
        private int _dispatchDepth;
        private int _version;
        private bool _hasTombstones;

        public BindableProperty(T initialValue = default) => _value = initialValue;

        public T Value
        {
            get => _value;
            set
            {
                if (EqualityComparer<T>.Default.Equals(_value, value)) return;
                _value = value;
                Notify();
            }
        }

        public IReadOnlyBindable<T> AsReadOnly() => this;

        public void Bind(Action<T> listener, BindingScope scope = null, bool invokeImmediately = true)
        {
            if (listener == null) throw new ArgumentNullException(nameof(listener));
            foreach (Subscription existing in _listeners)
                if (existing.Listener == listener)
                    throw new InvalidOperationException("监听器已绑定到该属性。");

            var subscription = new Subscription(listener);
            scope?.Add(ReleaseBinding, this, subscription);
            _listeners.Add(subscription);
            if (invokeImmediately) listener(_value);
        }

        public void Unbind(Action<T> listener)
        {
            if (listener == null) throw new ArgumentNullException(nameof(listener));
            for (int i = 0; i < _listeners.Count; i++)
            {
                if (_listeners[i].Listener != listener) continue;
                RemoveAt(i);
                return;
            }
        }

        private void RemoveBinding(Subscription subscription)
        {
            int index = _listeners.IndexOf(subscription);
            if (index >= 0) RemoveAt(index);
        }

        private void RemoveAt(int index)
        {
            if (_dispatchDepth == 0) _listeners.RemoveAt(index);
            else
            {
                _listeners[index] = default;
                _hasTombstones = true;
            }
        }

        private void Notify()
        {
            int count = _listeners.Count;
            int version = unchecked(++_version);
            T value = _value;
            _dispatchDepth++;
            try
            {
                for (int i = 0; i < count && version == _version; i++)
                    _listeners[i].Listener?.Invoke(value);
            }
            finally
            {
                _dispatchDepth--;
                if (_dispatchDepth == 0 && _hasTombstones)
                {
                    _listeners.RemoveAll(IsTombstone);
                    _hasTombstones = false;
                }
            }
        }

        private static readonly Predicate<Subscription> IsTombstone = entry => entry.Listener == null;

        private readonly struct Subscription : IEquatable<Subscription>
        {
            private readonly object _identity;
            public Action<T> Listener { get; }

            public Subscription(Action<T> listener)
            {
                Listener = listener;
                _identity = new object();
            }

            public bool Equals(Subscription other) => ReferenceEquals(_identity, other._identity);
        }
    }
}
