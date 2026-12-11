using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Entity.Core.Contracts;

namespace LiteFramework.Entity.Core
{
    /// <summary>维护实体句柄的代次，并通过工厂借还视图。</summary>
    public sealed class EntityService : IEntityService
    {
        private sealed class Entry
        {
            public readonly EntityHandle Handle;
            public readonly EntityDescriptor Descriptor;
            public readonly IEntityView View;

            public Entry(EntityHandle handle, EntityDescriptor descriptor, IEntityView view)
            {
                Handle = handle;
                Descriptor = descriptor;
                View = view;
            }
        }

        private readonly object _gate = new();
        private readonly IEntityViewFactory _factory;
        private readonly Dictionary<int, Entry> _active = new();
        private readonly Stack<int> _freeIds = new();
        private int _nextId;
        private int _generation;
        private int _operations;
        private bool _disposed;

        public EntityService(IEntityViewFactory factory) =>
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));

        public int ActiveCount
        {
            get { lock (_gate) { ThrowIfDisposed(); return _active.Count; } }
        }

        public async ValueTask<EntityHandle> SpawnAsync(EntityDescriptor descriptor, object context = null,
            CancellationToken ct = default)
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                if (descriptor == null) throw new ArgumentNullException(nameof(descriptor));
                ct.ThrowIfCancellationRequested();
                _operations++;
            }

            IEntityView view = null;
            EntityHandle handle = default;
            bool bindingStarted = false;
            bool published = false;
            try
            {
                view = await _factory.AcquireAsync(descriptor, ct);
                lock (_gate)
                {
                    ThrowIfDisposed();
                    ct.ThrowIfCancellationRequested();
                    if (view == null) return default;

                    int generation = checked(++_generation);
                    int id = _freeIds.Count > 0 ? _freeIds.Pop() : checked(++_nextId);
                    handle = new EntityHandle(id, generation);
                }

                bindingStarted = true;
                view.OnBind(handle, context);
                lock (_gate)
                {
                    ThrowIfDisposed();
                    ct.ThrowIfCancellationRequested();
                    _active.Add(handle.Id, new Entry(handle, descriptor, view));
                    published = true;
                }
                return handle;
            }
            finally
            {
                try
                {
                    if (!published && view != null)
                    {
                        try
                        {
                            if (bindingStarted) view.OnUnbind();
                        }
                        finally
                        {
                            try { _factory.Release(descriptor, view); }
                            finally { if (handle.IsValid) RecycleId(handle.Id); }
                        }
                    }
                }
                finally { EndOperation(); }
            }
        }

        public bool Despawn(EntityHandle handle)
        {
            Entry entry;
            lock (_gate)
            {
                ThrowIfDisposed();
                if (!TryGetEntry(handle, out entry)) return false;
                _active.Remove(handle.Id);
                _operations++;
            }
            try { Release(entry); }
            finally { EndOperation(); }
            return true;
        }

        public int DespawnGroup(string group)
        {
            if (string.IsNullOrWhiteSpace(group)) throw new ArgumentException("实体分组不能为空。", nameof(group));
            return DespawnMatching(group);
        }

        public int DespawnAll() => DespawnMatching(null);

        public bool TryGetView(EntityHandle handle, out IEntityView view)
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                bool found = TryGetEntry(handle, out Entry entry);
                view = entry?.View;
                return found;
            }
        }

        public bool TryGetView<TView>(EntityHandle handle, out TView view) where TView : class, IEntityView
        {
            TryGetView(handle, out IEntityView candidate);
            view = candidate as TView;
            return view != null;
        }

        public void Dispose()
        {
            List<Entry> entries;
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                entries = TakeEntries(null);
                _operations++;
            }
            try { ReleaseAll(entries); }
            finally { EndOperation(); }
        }

        private int DespawnMatching(string group)
        {
            List<Entry> entries;
            lock (_gate)
            {
                ThrowIfDisposed();
                entries = TakeEntries(group);
                if (entries.Count == 0) return 0;
                _operations++;
            }
            try { ReleaseAll(entries); }
            finally { EndOperation(); }
            return entries.Count;
        }

        private List<Entry> TakeEntries(string group)
        {
            var entries = new List<Entry>();
            foreach (Entry entry in _active.Values)
                if (group == null || entry.Descriptor.Group == group) entries.Add(entry);
            foreach (Entry entry in entries) _active.Remove(entry.Handle.Id);
            return entries;
        }

        private bool TryGetEntry(EntityHandle handle, out Entry entry)
        {
            if (_active.TryGetValue(handle.Id, out entry) && entry.Handle == handle) return true;
            entry = null;
            return false;
        }

        private void ReleaseAll(List<Entry> entries)
        {
            List<Exception> errors = null;
            foreach (Entry entry in entries)
            {
                try { Release(entry); }
                catch (Exception error) { (errors ??= new List<Exception>()).Add(error); }
            }

            if (errors != null) throw new AggregateException(errors);
        }

        private void Release(Entry entry)
        {
            try { entry.View.OnUnbind(); }
            finally
            {
                try { _factory.Release(entry.Descriptor, entry.View); }
                finally { RecycleId(entry.Handle.Id); }
            }
        }

        private void RecycleId(int id)
        {
            lock (_gate)
                if (!_disposed) _freeIds.Push(id);
        }

        private void EndOperation()
        {
            bool clear;
            lock (_gate) clear = --_operations == 0 && _disposed;
            if (clear) _factory.ClearPool();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(EntityService));
        }
    }
}
