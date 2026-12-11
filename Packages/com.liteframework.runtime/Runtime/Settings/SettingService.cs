// Responsibility: Persists typed settings and notifies subscribers when their values change.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Contracts.Serialization;
using LiteFramework.Contracts.Settings;
using LiteFramework.Contracts.Vfs;
using LiteFramework.Core.Errors;
using LiteFramework.Core.Logging;

namespace LiteFramework.Runtime.Settings
{
    public sealed class SettingService : ISettingService, IDisposable
    {
        private readonly SafeRelativePath _filePath;
        private readonly IVirtualFileSystem _files;
        private readonly ITextSerializer _serializer;
        private readonly CategoryLogger _log;
        private readonly object _gate = new object();
        private readonly SemaphoreSlim _io = new SemaphoreSlim(1, 1);
        private Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, ISettingEntry> _settings = new Dictionary<string, ISettingEntry>(StringComparer.Ordinal);
        private long _revision;
        private bool _dirty;
        private bool _disposed;

        public SettingService(IVirtualFileSystem files, ITextSerializer serializer, ILogger logger = null, string filePath = "settings.json")
        {
            _files = files ?? throw new ArgumentNullException(nameof(files));
            _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
            _filePath = new SafeRelativePath(filePath);
            _log = logger == null ? Log.For(nameof(SettingService)) : Log.For(nameof(SettingService), logger);
        }

        public bool IsDirty
        {
            get { lock (_gate) { ThrowIfDisposed(); return _dirty; } }
        }

        public ISetting<T> Get<T>(string key, T defaultValue = default)
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("A setting key is required.", nameof(key));
                if (!_settings.TryGetValue(key, out ISettingEntry entry))
                {
                    var setting = new Setting<T>(this, key, defaultValue);
                    _settings.Add(key, setting);
                    return setting;
                }
                if (entry is Setting<T> existing) return existing;
                throw new InvalidOperationException($"Setting '{key}' is already registered with another type.");
            }
        }

        public void Load() => LoadCoreAsync(false, default).GetAwaiter().GetResult();
        public Task LoadAsync(CancellationToken ct = default) => LoadCoreAsync(true, ct);
        public void Save() => SaveCoreAsync(false, default).GetAwaiter().GetResult();
        public Task SaveAsync(CancellationToken ct = default) => SaveCoreAsync(true, ct);
        public void SaveIfDirty() => SaveCoreAsync(false, default).GetAwaiter().GetResult();
        public Task SaveIfDirtyAsync(CancellationToken ct = default) => SaveCoreAsync(true, ct);

        private async Task LoadCoreAsync(bool asynchronous, CancellationToken ct)
        {
            var notifications = new List<Action>();
            await EnterIoAsync(asynchronous, ct).ConfigureAwait(false);
            try
            {
                long revision;
                lock (_gate) { ThrowIfDisposed(); revision = _revision; }
                Dictionary<string, string> loaded;
                try
                {
                    loaded = asynchronous
                        ? await _files.ReadJsonAsync<Dictionary<string, string>>(_serializer, _filePath.Value, ct: ct).ConfigureAwait(false)
                        : _files.ReadJson<Dictionary<string, string>>(_serializer, _filePath.Value);
                }
                catch (Exception ex) when (IsContentFailure(ex))
                {
                    _log.Warning($"Setting data could not be read: {ex.Message}");
                    loaded = null;
                }
                ct.ThrowIfCancellationRequested();

                lock (_gate)
                {
                    ThrowIfDisposed();
                    if (_revision != revision) return;
                    var next = loaded == null ? new Dictionary<string, string>(StringComparer.Ordinal)
                        : new Dictionary<string, string>(loaded, StringComparer.Ordinal);
                    foreach (ISettingEntry entry in _settings.Values)
                    {
                        Action notification = entry.Compare(_values, next);
                        if (notification != null) notifications.Add(notification);
                    }
                    _values = next;
                    _dirty = false;
                    _revision++;
                }
            }
            finally { _io.Release(); }
            foreach (Action notification in notifications) notification();
        }

        private async Task SaveCoreAsync(bool asynchronous, CancellationToken ct)
        {
            await EnterIoAsync(asynchronous, ct).ConfigureAwait(false);
            try
            {
                Dictionary<string, string> snapshot;
                long revision;
                lock (_gate)
                {
                    ThrowIfDisposed();
                    if (!_dirty) return;
                    snapshot = new Dictionary<string, string>(_values, StringComparer.Ordinal);
                    revision = _revision;
                }
                try
                {
                    if (asynchronous) await _files.WriteJsonAsync(_serializer, _filePath.Value, snapshot, ct).ConfigureAwait(false);
                    else _files.WriteJson(_serializer, _filePath.Value, snapshot);
                }
                catch (Exception ex) when (IsContentFailure(ex))
                {
                    _log.Error("Saving settings failed.", ex);
                    return;
                }
                lock (_gate)
                {
                    if (_revision == revision) _dirty = false;
                }
            }
            finally { _io.Release(); }
        }

        private Task EnterIoAsync(bool asynchronous, CancellationToken ct)
        {
            lock (_gate) ThrowIfDisposed();
            if (asynchronous) return _io.WaitAsync(ct);
            _io.Wait(ct);
            return Task.CompletedTask;
        }

        private static bool IsContentFailure(Exception exception) => exception is LiteException ||
            exception is System.IO.IOException || exception is UnauthorizedAccessException || exception is FormatException;

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                foreach (ISettingEntry entry in _settings.Values) entry.Close();
                _settings.Clear();
                _values.Clear();
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(SettingService));
        }

        private interface ISettingEntry
        {
            Action Compare(Dictionary<string, string> previous, Dictionary<string, string> next);
            void Close();
        }

        private sealed class Setting<T> : ISetting<T>, ISettingEntry
        {
            private readonly SettingService _owner;
            private readonly string _key;
            private readonly T _defaultValue;
            private Action<T> _changed;

            public Setting(SettingService owner, string key, T defaultValue)
            {
                _owner = owner;
                _key = key;
                _defaultValue = defaultValue;
            }

            public T Value
            {
                get
                {
                    lock (_owner._gate)
                    {
                        _owner.ThrowIfDisposed();
                        return Read(_owner._values);
                    }
                }
                set
                {
                    Action<T> changed;
                    lock (_owner._gate)
                    {
                        _owner.ThrowIfDisposed();
                        if (EqualityComparer<T>.Default.Equals(Read(_owner._values), value)) return;
                        _owner._values[_key] = _owner._serializer.Serialize(value);
                        _owner._revision++;
                        _owner._dirty = true;
                        changed = _changed;
                    }
                    changed?.Invoke(value);
                }
            }

            public string Key => _key;

            public event Action<T> Changed
            {
                add { lock (_owner._gate) { _owner.ThrowIfDisposed(); _changed += value; } }
                remove { lock (_owner._gate) { _owner.ThrowIfDisposed(); _changed -= value; } }
            }

            public Action Compare(Dictionary<string, string> previous, Dictionary<string, string> next)
            {
                Action<T> changed = _changed;
                if (changed == null) return null;
                T value = Read(next);
                return EqualityComparer<T>.Default.Equals(Read(previous), value) ? null : () => changed(value);
            }

            public void Close() => _changed = null;

            private T Read(Dictionary<string, string> values)
            {
                if (!values.TryGetValue(_key, out string text)) return _defaultValue;
                try { return _owner._serializer.Deserialize<T>(text); }
                catch (Exception ex) when (IsContentFailure(ex))
                {
                    _owner._log.Warning($"Using the default for setting '{_key}': {ex.Message}");
                    return _defaultValue;
                }
            }
        }
    }
}
