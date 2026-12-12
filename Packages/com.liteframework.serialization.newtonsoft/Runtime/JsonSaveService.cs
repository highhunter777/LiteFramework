using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Save;
using LiteFramework.Core.Serialization;

namespace LiteFramework.Serialization.Newtonsoft
{
    /// <summary>保存带有数据结构版本号的存档信封。</summary>
    public sealed class SaveEnvelope<T>
    {
        public int SchemaVersion { get; set; }
        public T Data { get; set; }
    }

    /// <summary>使用存档存储与文本序列化器读写类型化存档。</summary>
    public sealed class JsonSaveService
    {
        private readonly ISaveStore _store;
        private readonly ITextSerializer _serializer;
        public JsonSaveService(ISaveStore store, ITextSerializer serializer)
        { _store = store ?? throw new ArgumentNullException(nameof(store)); _serializer = serializer ?? throw new ArgumentNullException(nameof(serializer)); }
        public async Task SaveAsync<T>(string key, T value, int schemaVersion, CancellationToken ct = default)
        { await _store.WriteAtomicAsync(key, System.Text.Encoding.UTF8.GetBytes(_serializer.Serialize(new SaveEnvelope<T> { SchemaVersion = schemaVersion, Data = value })), ct).ConfigureAwait(false); }
        public async ValueTask<T> LoadAsync<T>(string key, int schemaVersion, Func<int, T, T> migrate = null, CancellationToken ct = default)
        {
            byte[] bytes = await _store.ReadAsync(key, ct).ConfigureAwait(false);
            try { return Decode<T>(bytes, schemaVersion, migrate); }
            catch when (_store is AtomicFileSaveStore files)
            { byte[] backup = await files.ReadBackupAsync(key, ct).ConfigureAwait(false); return Decode<T>(backup, schemaVersion, migrate); }
        }
        private T Decode<T>(byte[] bytes, int schemaVersion, Func<int, T, T> migrate)
        {
            SaveEnvelope<T> envelope = _serializer.Deserialize<SaveEnvelope<T>>(System.Text.Encoding.UTF8.GetString(bytes));
            if (envelope == null) throw new InvalidDataException("存档信封为空。");
            if (envelope.SchemaVersion != schemaVersion)
            {
                if (migrate == null) throw new InvalidDataException("存档版本不匹配且未提供迁移函数。");
                envelope.Data = migrate(envelope.SchemaVersion, envelope.Data);
                envelope.SchemaVersion = schemaVersion;
            }
            return envelope.Data;
        }
    }

    /// <summary>使用临时文件与备份轮换实现原子本地存档。</summary>
    public sealed class AtomicFileSaveStore : ISaveStore
    {
        private readonly string _directory;
        public AtomicFileSaveStore(string directory = null) => _directory = Path.GetFullPath(directory ?? Path.Combine(UnityEngine.Application.persistentDataPath, "Saves"));
        public async ValueTask<byte[]> ReadAsync(string key, CancellationToken ct = default)
        {
            ValidateKey(key); ct.ThrowIfCancellationRequested(); string path = GetPath(key);
            try { return await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false); }
            catch (FileNotFoundException) { return await ReadBackupAsync(key, ct).ConfigureAwait(false); }
            catch (DirectoryNotFoundException) { return await ReadBackupAsync(key, ct).ConfigureAwait(false); }
            catch (IOException) { return await ReadBackupAsync(key, ct).ConfigureAwait(false); }
        }
        public async Task WriteAtomicAsync(string key, byte[] data, CancellationToken ct = default)
        {
            ValidateKey(key); if (data == null) throw new ArgumentNullException(nameof(data)); ct.ThrowIfCancellationRequested();
            Directory.CreateDirectory(_directory); string path = GetPath(key); string temp = path + ".tmp"; string backup = path + ".bak";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous | FileOptions.WriteThrough))
            { await stream.WriteAsync(data, 0, data.Length, ct).ConfigureAwait(false); await stream.FlushAsync(ct).ConfigureAwait(false); stream.Flush(true); }
            ct.ThrowIfCancellationRequested();
            byte[] written = await File.ReadAllBytesAsync(temp, ct).ConfigureAwait(false);
            if (written.Length != data.Length) throw new IOException("临时存档长度校验失败。");
            for (int i = 0; i < data.Length; i++) if (written[i] != data[i]) throw new IOException("临时存档内容校验失败。");
            ct.ThrowIfCancellationRequested();
            if (File.Exists(path)) File.Replace(temp, path, backup, true);
            else File.Move(temp, path);
        }
        public Task DeleteAsync(string key, CancellationToken ct = default)
        { ValidateKey(key); ct.ThrowIfCancellationRequested(); string path = GetPath(key); foreach (string candidate in new[] { path, path + ".bak", path + ".tmp" }) if (File.Exists(candidate)) File.Delete(candidate); return Task.CompletedTask; }
        internal async Task<byte[]> ReadBackupAsync(string key, CancellationToken ct)
        { ValidateKey(key); ct.ThrowIfCancellationRequested(); return await File.ReadAllBytesAsync(GetPath(key) + ".bak", ct).ConfigureAwait(false); }
        private string GetPath(string key) => Path.Combine(_directory, key + ".sav");
        private static void ValidateKey(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("存档键不能为空。", nameof(key));
            for (int i = 0; i < key.Length; i++) if (!(char.IsLetterOrDigit(key[i]) || key[i] == '_' || key[i] == '-')) throw new ArgumentException("存档键只能包含字母、数字、下划线和连字符。", nameof(key));
        }
    }
}
