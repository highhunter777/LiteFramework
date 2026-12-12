using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Errors;
using LiteFramework.Config.Core;
using Luban;

namespace LiteFramework.Config.Luban
{
    /// <summary>串行构建和校验 Luban 配置，以单个快照发布配置与摘要。</summary>
    public sealed class LubanConfigContainer<TTables> : IDisposable, IConfigSnapshotService<TTables>
    {
        private static readonly ErrorCode ValidationFailed = new("config.luban.validation-failed");
        private readonly ILubanByteLoader _loader;
        private readonly Func<Func<string, ByteBuf>, TTables> _factory;
        private readonly Func<TTables, string> _validator;
        private readonly string[] _tableNames;
        private readonly bool _loadConcurrently;
        private readonly SemaphoreSlim _loadGate = new(1, 1);
        private readonly object _stateGate = new();
        private Snapshot _snapshot;
        private long _version;
        private Action<TTables> _reloaded;
        private Action<ConfigSnapshot<TTables>> _snapshotReloaded;
        private int _activeOperations;
        private bool _disposed;

        public LubanConfigContainer(ILubanByteLoader loader, LubanConfigOptions options,
            Func<Func<string, ByteBuf>, TTables> factory, Func<TTables, string> validator = null)
        {
            _loader = loader ?? throw new ArgumentNullException(nameof(loader));
            _factory = factory ?? throw new ArgumentNullException(nameof(factory));
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (options.TableNames == null) throw new ArgumentException("必须声明配置表名集合。", nameof(options));

            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (string name in options.TableNames)
            {
                LubanConfigOptions.ValidateTableName(name);
                if (!names.Add(name)) throw new ArgumentException($"配置表“{name}”重复声明。", nameof(options));
            }

            _tableNames = new string[names.Count];
            names.CopyTo(_tableNames);
            Array.Sort(_tableNames, StringComparer.Ordinal);
            _loadConcurrently = options.LoadConcurrently;
            _validator = validator;
        }

        public bool IsLoaded => ReadSnapshot() != null;
        public TTables Current => (ReadSnapshot() ?? throw new InvalidOperationException("配置尚未加载。")).Tables;
        public string DigestHex => ReadSnapshot()?.DigestHex ?? string.Empty;
        public ConfigSnapshot<TTables> CurrentSnapshot
        {
            get
            {
                Snapshot snapshot = ReadSnapshot();
                return snapshot == null ? null : new ConfigSnapshot<TTables>(snapshot.Tables, snapshot.DigestHex, snapshot.Version, snapshot.LoadedAtUtc);
            }
        }

        event Action<ConfigSnapshot<TTables>> IConfigSnapshotService<TTables>.Reloaded
        {
            add { lock (_stateGate) { ThrowIfDisposed(); _snapshotReloaded += value; } }
            remove { lock (_stateGate) { ThrowIfDisposed(); _snapshotReloaded -= value; } }
        }

        public event Action<TTables> Reloaded
        {
            add { lock (_stateGate) { ThrowIfDisposed(); _reloaded += value; } }
            remove { lock (_stateGate) { ThrowIfDisposed(); _reloaded -= value; } }
        }

        public ValueTask<TTables> LoadAsync(CancellationToken ct = default) => LoadCoreAsync(false, ct);
        public ValueTask<TTables> ReloadAsync(CancellationToken ct = default) => LoadCoreAsync(true, ct);

        public void Dispose()
        {
            lock (_stateGate)
            {
                if (_disposed) return;
                _disposed = true;
                _snapshot = null;
                _reloaded = null;
                _snapshotReloaded = null;
                if (_activeOperations == 0) _loadGate.Dispose();
            }
        }

        private async ValueTask<TTables> LoadCoreAsync(bool reload, CancellationToken ct)
        {
            lock (_stateGate)
            {
                ThrowIfDisposed();
                _activeOperations++;
            }

            bool entered = false;
            try
            {
                await _loadGate.WaitAsync(ct);
                entered = true;
                Snapshot previous = ReadSnapshot();
                if (!reload && previous != null) return previous.Tables;

                byte[][] bytes = await ReadTablesAsync(ct);
                ct.ThrowIfCancellationRequested();
                string digest = ComputeDigest(bytes);
                TTables tables = _factory(tableName =>
                {
                    int index = Array.BinarySearch(_tableNames, tableName, StringComparer.Ordinal);
                    if (index < 0) throw new ArgumentException($"构造器请求了未声明的表“{tableName}”。", nameof(tableName));
                    return new ByteBuf((byte[])bytes[index].Clone());
                });
                string error = _validator?.Invoke(tables);
                if (!string.IsNullOrEmpty(error))
                    throw new LiteException(ValidationFailed, error);

                Action<TTables> reloaded;
                Action<ConfigSnapshot<TTables>> snapshotReloaded;
                Snapshot published;
                lock (_stateGate)
                {
                    ThrowIfDisposed();
                    ct.ThrowIfCancellationRequested();
                    _snapshot = new Snapshot(tables, digest, ++_version, DateTime.UtcNow);
                    reloaded = _reloaded;
                    published = _snapshot;
                    snapshotReloaded = _snapshotReloaded;
                }
                reloaded?.Invoke(tables);
                snapshotReloaded?.Invoke(new ConfigSnapshot<TTables>(published.Tables, published.DigestHex, published.Version, published.LoadedAtUtc));
                return tables;
            }
            finally
            {
                if (entered) _loadGate.Release();
                lock (_stateGate)
                {
                    if (--_activeOperations == 0 && _disposed) _loadGate.Dispose();
                }
            }
        }

        private async Task<byte[][]> ReadTablesAsync(CancellationToken ct)
        {
            if (_loadConcurrently)
            {
                var tasks = new Task<byte[]>[_tableNames.Length];
                for (int i = 0; i < tasks.Length; i++)
                    tasks[i] = ReadTableAsync(_tableNames[i], ct);
                return await Task.WhenAll(tasks);
            }

            var bytes = new byte[_tableNames.Length][];
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = await ReadTableAsync(_tableNames[i], ct);
            return bytes;
        }

        private async Task<byte[]> ReadTableAsync(string name, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return await _loader.LoadTableBytesAsync(name, ct)
                ?? throw new InvalidOperationException($"配置加载器未返回表“{name}”的字节。");
        }

        private string ComputeDigest(byte[][] bytes)
        {
            // 长度按固定小端序编码，区分表名和数据的边界。
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var length = new byte[sizeof(int)];
            for (int i = 0; i < _tableNames.Length; i++)
            {
                Append(Encoding.UTF8.GetBytes(_tableNames[i]));
                Append(bytes[i]);
            }

            return BitConverter.ToString(hash.GetHashAndReset()).Replace("-", string.Empty).ToLowerInvariant();

            void Append(byte[] data)
            {
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(length, data.Length);
                hash.AppendData(length);
                hash.AppendData(data);
            }
        }

        private Snapshot ReadSnapshot()
        {
            lock (_stateGate)
            {
                ThrowIfDisposed();
                return _snapshot;
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(LubanConfigContainer<TTables>));
        }

        /// <summary>保存一次成功加载的配置和摘要。</summary>
        private sealed class Snapshot
        {
            public Snapshot(TTables tables, string digestHex, long version, DateTime loadedAtUtc)
            {
                Tables = tables;
                DigestHex = digestHex;
                Version = version;
                LoadedAtUtc = loadedAtUtc;
            }

            public TTables Tables { get; }
            public string DigestHex { get; }
            public long Version { get; }
            public DateTime LoadedAtUtc { get; }
        }
    }
}
