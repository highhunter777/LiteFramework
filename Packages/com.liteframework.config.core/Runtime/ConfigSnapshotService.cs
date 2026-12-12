using System;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Event;

namespace LiteFramework.Config.Core
{
    /// <summary>保存一次成功加载的不可变配置快照。</summary>
    public sealed class ConfigSnapshot<TConfig>
    {
        public ConfigSnapshot(TConfig value, string digestHex, long version, DateTime loadedAtUtc)
        {
            Value = value;
            DigestHex = digestHex ?? string.Empty;
            Version = version;
            LoadedAtUtc = loadedAtUtc;
        }
        public TConfig Value { get; }
        public string DigestHex { get; }
        public long Version { get; }
        public DateTime LoadedAtUtc { get; }
    }

    /// <summary>表示配置源返回的候选配置及其摘要。</summary>
    public sealed class ConfigLoadResult<TConfig>
    {
        public ConfigLoadResult(TConfig value, string digestHex) { Value = value; DigestHex = digestHex ?? string.Empty; }
        public TConfig Value { get; }
        public string DigestHex { get; }
    }

    /// <summary>定义可取消的异步配置加载源。</summary>
    public interface IConfigSource<TConfig>
    {
        ValueTask<ConfigLoadResult<TConfig>> LoadAsync(CancellationToken ct = default);
    }

    /// <summary>提供配置快照读取、初次加载与原子重载。</summary>
    public interface IConfigSnapshotService<TConfig> : IDisposable
    {
        bool IsLoaded { get; }
        TConfig Current { get; }
        ConfigSnapshot<TConfig> CurrentSnapshot { get; }
        string DigestHex { get; }
        event Action<ConfigSnapshot<TConfig>> Reloaded;
        ValueTask<TConfig> LoadAsync(CancellationToken ct = default);
        ValueTask<TConfig> ReloadAsync(CancellationToken ct = default);
    }

    /// <summary>通知配置快照已成功切换。</summary>
    public readonly struct ConfigReloadedEvent<TConfig>
    {
        public ConfigReloadedEvent(ConfigSnapshot<TConfig> snapshot) { Snapshot = snapshot; }
        public ConfigSnapshot<TConfig> Snapshot { get; }
    }

    /// <summary>串行加载、校验并原子发布配置快照。</summary>
    public sealed class ConfigSnapshotService<TConfig> : IConfigSnapshotService<TConfig>
    {
        private readonly IConfigSource<TConfig> _source;
        private readonly Func<TConfig, string> _validator;
        private readonly IEventBus _eventBus;
        private readonly SemaphoreSlim _loadGate = new(1, 1);
        private readonly object _gate = new();
        private ConfigSnapshot<TConfig> _snapshot;
        private Action<ConfigSnapshot<TConfig>> _reloaded;
        private bool _disposed;
        public ConfigSnapshotService(IConfigSource<TConfig> source, Func<TConfig, string> validator = null, IEventBus eventBus = null)
        { _source = source ?? throw new ArgumentNullException(nameof(source)); _validator = validator; _eventBus = eventBus; }
        public bool IsLoaded => ReadSnapshot() != null;
        public TConfig Current => (CurrentSnapshot ?? throw new InvalidOperationException("配置尚未加载。")).Value;
        public ConfigSnapshot<TConfig> CurrentSnapshot => ReadSnapshot();
        public string DigestHex => CurrentSnapshot?.DigestHex ?? string.Empty;
        public event Action<ConfigSnapshot<TConfig>> Reloaded
        {
            add { lock (_gate) { ThrowIfDisposed(); _reloaded += value; } }
            remove { lock (_gate) { ThrowIfDisposed(); _reloaded -= value; } }
        }
        public ValueTask<TConfig> LoadAsync(CancellationToken ct = default) => LoadCoreAsync(false, ct);
        public ValueTask<TConfig> ReloadAsync(CancellationToken ct = default) => LoadCoreAsync(true, ct);
        public void Dispose()
        {
            lock (_gate) { if (_disposed) return; _disposed = true; _snapshot = null; _reloaded = null; }
        }
        private async ValueTask<TConfig> LoadCoreAsync(bool reload, CancellationToken ct)
        {
            lock (_gate) ThrowIfDisposed();
            await _loadGate.WaitAsync(ct);
            try
            {
                lock (_gate) { ThrowIfDisposed(); if (!reload && _snapshot != null) return _snapshot.Value; }
                ConfigLoadResult<TConfig> result = await _source.LoadAsync(ct);
                if (result == null) throw new InvalidOperationException("配置源未返回加载结果。");
                string error = _validator?.Invoke(result.Value);
                if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException(error);
                ct.ThrowIfCancellationRequested();
                ConfigSnapshot<TConfig> next;
                Action<ConfigSnapshot<TConfig>> callback;
                lock (_gate)
                {
                    ThrowIfDisposed();
                    next = new ConfigSnapshot<TConfig>(result.Value, result.DigestHex, (_snapshot?.Version ?? 0) + 1, DateTime.UtcNow);
                    _snapshot = next;
                    callback = _reloaded;
                }
                callback?.Invoke(next);
                _eventBus?.Publish(new ConfigReloadedEvent<TConfig>(next));
                return next.Value;
            }
            finally { _loadGate.Release(); }
        }
        private ConfigSnapshot<TConfig> ReadSnapshot() { lock (_gate) { ThrowIfDisposed(); return _snapshot; } }
        private void ThrowIfDisposed() { if (_disposed) throw new ObjectDisposedException(nameof(ConfigSnapshotService<TConfig>)); }
    }
}
