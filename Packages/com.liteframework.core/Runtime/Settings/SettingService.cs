using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Errors;
using LiteFramework.Core.Logging;
using LiteFramework.Core.Serialization;
using LiteFramework.Core.Vfs;

namespace LiteFramework.Core.Settings
{
    /// <summary>
    /// 管理类型化设置及其持久化。
    /// </summary>
    public sealed class SettingService : ISettingService, IDisposable
    {
        private readonly SafeRelativePath _filePath;
        private readonly IVirtualFileSystem _files;
        private readonly ITextSerializer _serializer;
        private readonly ILogger _logger;
        private readonly object _gate = new();
        private readonly SemaphoreSlim _io = new(1, 1);
        private readonly Dictionary<string, ISettingEntry> _settings = new(StringComparer.Ordinal);
        private Dictionary<string, string> _values = new(StringComparer.Ordinal);
        private long _revision;
        private int _ioUsers;
        private bool _dirty;
        private bool _disposed;

        public SettingService(IVirtualFileSystem files, ITextSerializer serializer, ILogger logger = null,
            string filePath = "settings.json")
        {
            _files = files ?? throw new ArgumentNullException(nameof(files));
            _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer));
            _logger = logger;
            _filePath = new SafeRelativePath(filePath);
        }

        public bool IsDirty { get { lock (_gate) { ThrowIfDisposed(); return _dirty; } } }

        public ISetting<T> Get<T>(string key, T defaultValue = default)
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("A setting key is required.", nameof(key));
                if (_settings.TryGetValue(key, out var existing))
                {
                    if (existing is ISetting<T> setting) return setting;
                    throw new InvalidOperationException($"Setting '{key}' already has another type.");
                }

                var created = new Setting<T>(this, key, defaultValue);
                _settings.Add(key, created);
                return created;
            }
        }

        public void Load()
        {
            List<Action> notifications;
            using (EnterSynchronousIo())
            {
                long revision = GetRevision();
                Dictionary<string, string> loaded;
                try { loaded = _files.ReadJson<Dictionary<string, string>>(_serializer, _filePath.Value); }
                catch (Exception error) when (IsContentFailure(error)) { loaded = UseDefaults(error); }
                notifications = ApplyLoad(revision, loaded);
            }
            Notify(notifications);
        }

        public async Task LoadAsync(CancellationToken ct = default)
        {
            List<Action> notifications;
            using (await EnterAsyncIo(ct))
            {
                long revision = GetRevision();
                Dictionary<string, string> loaded;
                try { loaded = await _files.ReadJsonAsync<Dictionary<string, string>>(_serializer, _filePath.Value, ct: ct); }
                catch (Exception error) when (IsContentFailure(error)) { loaded = UseDefaults(error); }
                ct.ThrowIfCancellationRequested();
                notifications = ApplyLoad(revision, loaded);
            }
            Notify(notifications);
        }

        public void Save() => SaveCore(onlyIfDirty: false);
        public void SaveIfDirty() => SaveCore(onlyIfDirty: true);
        public Task SaveAsync(CancellationToken ct = default) => SaveCoreAsync(onlyIfDirty: false, ct);
        public Task SaveIfDirtyAsync(CancellationToken ct = default) => SaveCoreAsync(onlyIfDirty: true, ct);

        private void SaveCore(bool onlyIfDirty)
        {
            using (EnterSynchronousIo())
            {
                if (!TrySnapshot(onlyIfDirty, out var snapshot, out long revision)) return;
                try { _files.WriteJson(_serializer, _filePath.Value, snapshot); }
                catch (Exception error) when (IsContentFailure(error))
                {
                    _logger?.Write(LogLevel.Warning, "Could not save settings.", error);
                    return;
                }
                MarkSaved(revision);
            }
        }

        private async Task SaveCoreAsync(bool onlyIfDirty, CancellationToken ct)
        {
            using (await EnterAsyncIo(ct))
            {
                if (!TrySnapshot(onlyIfDirty, out var snapshot, out long revision)) return;
                try { await _files.WriteJsonAsync(_serializer, _filePath.Value, snapshot, ct); }
                catch (Exception error) when (IsContentFailure(error))
                {
                    _logger?.Write(LogLevel.Warning, "Could not save settings.", error);
                    return;
                }
                MarkSaved(revision);
            }
        }

        private Dictionary<string, string> UseDefaults(Exception error)
        {
            _logger?.Write(LogLevel.Warning, "Could not read settings. Using defaults.", error);
            return null;
        }

        private long GetRevision()
        {
            lock (_gate) { ThrowIfDisposed(); return _revision; }
        }

        private List<Action> ApplyLoad(long revision, Dictionary<string, string> loaded)
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                if (revision != _revision) return null;
                var next = loaded == null ? new Dictionary<string, string>(StringComparer.Ordinal)
                    : new Dictionary<string, string>(loaded, StringComparer.Ordinal);
                var notifications = new List<Action>();
                foreach (var entry in _settings.Values)
                {
                    Action notification = entry.Refresh(next);
                    if (notification != null) notifications.Add(notification);
                }
                _values = next;
                _dirty = false;
                _revision++;
                return notifications;
            }
        }

        private static void Notify(List<Action> notifications)
        {
            if (notifications == null) return;
            foreach (var notify in notifications) notify();
        }

        private bool TrySnapshot(bool onlyIfDirty, out Dictionary<string, string> snapshot, out long revision)
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                revision = _revision;
                snapshot = onlyIfDirty && !_dirty ? null : new Dictionary<string, string>(_values, StringComparer.Ordinal);
                return snapshot != null;
            }
        }

        private void MarkSaved(long revision)
        {
            lock (_gate)
            {
                if (_revision == revision) _dirty = false;
            }
        }

        private IoLease EnterSynchronousIo()
        {
            BeginIo();
            // 异步操作可能需要当前调用方的上下文才能完成。
            if (_io.Wait(0)) return new IoLease(this);
            EndIo();
            throw new InvalidOperationException("A settings operation is in progress. Use the asynchronous API.");
        }

        private async Task<IoLease> EnterAsyncIo(CancellationToken ct)
        {
            BeginIo();
            try
            {
                await _io.WaitAsync(ct);
                return new IoLease(this);
            }
            catch
            {
                EndIo();
                throw;
            }
        }

        private void BeginIo()
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                _ioUsers++;
            }
        }

        private void EndIo()
        {
            lock (_gate)
            {
                if (--_ioUsers == 0 && _disposed) _io.Dispose();
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                foreach (var entry in _settings.Values) entry.Close();
                _settings.Clear();
                _values.Clear();
                if (_ioUsers == 0) _io.Dispose();
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(SettingService));
        }

        private static bool IsContentFailure(Exception error) => error is LiteException ||
            error is IOException || error is UnauthorizedAccessException || error is FormatException;

        /// <summary>
        /// 持有设置文件的互斥访问权，释放时归还。
        /// </summary>
        private readonly struct IoLease : IDisposable
        {
            private readonly SettingService _owner;
            public IoLease(SettingService owner) => _owner = owner;

            public void Dispose()
            {
                _owner._io.Release();
                _owner.EndIo();
            }
        }

        /// <summary>
        /// 为不同类型的设置项提供统一的持久化操作。
        /// </summary>
        private interface ISettingEntry
        {
            Action Refresh(Dictionary<string, string> values);
            void Close();
        }

        /// <summary>
        /// 保存指定类型的设置值并通知变更。
        /// </summary>
        private sealed class Setting<T> : ISetting<T>, ISettingEntry
        {
            private readonly SettingService _owner;
            private readonly T _defaultValue;
            private T _value;
            private Action<T> _changed;

            public Setting(SettingService owner, string key, T defaultValue)
            {
                _owner = owner;
                Key = key;
                _defaultValue = defaultValue;
                _value = Read(owner._values);
            }

            public string Key { get; }

            public T Value
            {
                get { lock (_owner._gate) { _owner.ThrowIfDisposed(); return _value; } }
                set
                {
                    Action<T> changed;
                    lock (_owner._gate)
                    {
                        _owner.ThrowIfDisposed();
                        if (EqualityComparer<T>.Default.Equals(_value, value)) return;
                        _owner._values[Key] = _owner._serializer.Serialize(value);
                        _value = value;
                        _owner._revision++;
                        _owner._dirty = true;
                        changed = _changed;
                    }
                    changed?.Invoke(value);
                }
            }

            public event Action<T> Changed
            {
                add { lock (_owner._gate) { _owner.ThrowIfDisposed(); _changed += value; } }
                remove { lock (_owner._gate) { _owner.ThrowIfDisposed(); _changed -= value; } }
            }

            public Action Refresh(Dictionary<string, string> values)
            {
                T next = Read(values);
                bool changed = !EqualityComparer<T>.Default.Equals(_value, next);
                _value = next;
                var handler = _changed;
                return changed && handler != null ? () => handler(next) : null;
            }

            public void Close() => _changed = null;

            private T Read(Dictionary<string, string> values)
            {
                if (!values.TryGetValue(Key, out string text)) return _defaultValue;
                try { return _owner._serializer.Deserialize<T>(text); }
                catch (Exception error) when (IsContentFailure(error))
                {
                    _owner._logger?.Write(LogLevel.Warning, $"Using the default for setting '{Key}'.", error);
                    return _defaultValue;
                }
            }
        }
    }
}
