using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HybridCLR;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Logging;
using UnityEngine;
using ILogger = LiteFramework.Core.Logging.ILogger;
using LogLevel = LiteFramework.Core.Logging.LogLevel;

namespace LiteFramework.HotUpdate.HybridClr
{
    /// <summary>通过资源契约预读并校验热更内容，再补充 AOT 元数据和加载热更程序集。</summary>
    public sealed class HybridClrHotUpdateService : IHotUpdateService
    {
        private readonly IAssetService _assets;
        private readonly ILogger _logger;
        private readonly string _manifestKey;
        private readonly string _aotPrefix;
        private readonly string _hotPrefix;
        private readonly string _entryTypeName;
        private readonly bool _verifySha256;
        private readonly Func<byte[], Assembly> _loadAssembly;
        private readonly Action<byte[]> _loadMetadata;
        private readonly List<Assembly> _assemblies = new();
        private readonly SemaphoreSlim _loadGate = new(1, 1);
        private AssemblyPayload[] _metadata;
        private AssemblyPayload[] _hotUpdate;
        private int _metadataApplied;

        public HybridClrHotUpdateService(IAssetService assets, HotUpdateOptions options, ILogger logger = null)
            : this(assets, options, DefaultAssemblyLoader, DefaultMetadataLoader, logger) { }

        internal HybridClrHotUpdateService(IAssetService assets, HotUpdateOptions options,
            Func<byte[], Assembly> loadAssembly, Action<byte[]> loadMetadata, ILogger logger = null)
        {
            _assets = assets ?? throw new ArgumentNullException(nameof(assets));
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (string.IsNullOrWhiteSpace(options.ManifestKey))
                throw new ArgumentException("热更清单地址不能为空。", nameof(options));

            _manifestKey = options.ManifestKey;
            _aotPrefix = options.AotMetadataPrefix?.TrimEnd('/');
            _hotPrefix = options.HotUpdatePrefix?.TrimEnd('/');
            _entryTypeName = options.EntryTypeName;
            _verifySha256 = options.VerifySha256;
            _loadAssembly = loadAssembly;
            _loadMetadata = loadMetadata;
            _logger = logger;
            LoadedAssemblies = _assemblies.AsReadOnly();
        }

        public bool IsLoaded { get; private set; }
        public IReadOnlyList<Assembly> LoadedAssemblies { get; }

        public async Task LoadAsync(CancellationToken ct = default)
        {
            await _loadGate.WaitAsync(ct);
            try
            {
                if (IsLoaded) return;
                if (_loadAssembly != null)
                {
                    if (_hotUpdate == null) await PrepareAsync(ct);
                    ct.ThrowIfCancellationRequested();
                    ApplyAssemblies();
                }
                IsLoaded = true;
                if (_logger?.IsEnabled(LogLevel.Info) == true)
                    _logger.Write(LogLevel.Info, $"热更初始化完成，已加载 {_assemblies.Count} 个热更程序集。");
            }
            finally { _loadGate.Release(); }
        }

        private async Task PrepareAsync(CancellationToken ct)
        {
            HotUpdateManifest manifest;
            using (var lease = await _assets.LoadAsync<TextAsset>(_manifestKey, ct))
                manifest = HotUpdateManifest.Parse(lease.Asset.text);

            var metadata = await ReadAssembliesAsync(manifest.AotMetadataAssemblies, _aotPrefix, ct);
            var hotUpdate = await ReadAssembliesAsync(manifest.HotUpdateAssemblies, _hotPrefix, ct);
            ct.ThrowIfCancellationRequested();
            _metadata = metadata;
            _hotUpdate = hotUpdate;
        }

        private async Task<AssemblyPayload[]> ReadAssembliesAsync(HotUpdateManifest.AssemblyFile[] files,
            string prefix, CancellationToken ct)
        {
            var payloads = new AssemblyPayload[files.Length];
            for (int i = 0; i < files.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var file = files[i];
                string key = string.IsNullOrEmpty(prefix) ? file.FileName : prefix + "/" + file.FileName;
                using var lease = await _assets.LoadAsync<TextAsset>(key, ct);
                byte[] bytes = lease.Asset.bytes;
                if (bytes.Length == 0) throw new InvalidDataException($"程序集内容为空：{key}。");
                if (_verifySha256) HotUpdateManifest.VerifySha256(file, bytes);
                payloads[i] = new AssemblyPayload(key, bytes);
            }
            return payloads;
        }

        private void ApplyAssemblies()
        {
            for (; _metadataApplied < _metadata.Length; _metadataApplied++)
            {
                var item = _metadata[_metadataApplied];
                if (_loadMetadata != null)
                {
                    try { _loadMetadata(item.Bytes); }
                    catch (Exception error) { throw new InvalidDataException($"AOT 元数据加载失败：{item.Key}。", error); }
                }
                _metadata[_metadataApplied] = default;
            }

            for (int index = _assemblies.Count; index < _hotUpdate.Length; index++)
            {
                var item = _hotUpdate[index];
                try { _assemblies.Add(_loadAssembly(item.Bytes)); }
                catch (Exception error) { throw new InvalidDataException($"热更程序集加载失败：{item.Key}。", error); }
                _hotUpdate[index] = default;
            }

            _metadata = null;
            _hotUpdate = null;
        }

        public TEntry CreateEntry<TEntry>(string entryTypeName = null) where TEntry : class, IHotUpdateEntry
        {
            if (!IsLoaded) throw new InvalidOperationException("须先完成热更加载。");
            string name = entryTypeName ?? _entryTypeName;
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("热更入口类型名不能为空。", nameof(entryTypeName));

            Type entry = null;
            if (_loadAssembly == null)
                entry = Type.GetType(name, throwOnError: false);
            if (entry == null)
            {
                var candidates = _loadAssembly == null ? AppDomain.CurrentDomain.GetAssemblies() : LoadedAssemblies;
                string[] parts = name.Split(new[] { ',' }, 2);
                string assemblyName = parts.Length == 2 ? new AssemblyName(parts[1].Trim()).Name : null;
                foreach (var assembly in candidates)
                {
                    if (assemblyName != null && assembly.GetName().Name != assemblyName) continue;
                    Type match = assembly.GetType(parts[0].Trim(), throwOnError: false);
                    if (match == null) continue;
                    if (entry != null && entry != match)
                        throw new InvalidOperationException($"热更入口类型名有歧义：{name}。");
                    entry = match;
                }
            }

            if (entry == null || !typeof(TEntry).IsAssignableFrom(entry) || entry.IsAbstract ||
                entry.ContainsGenericParameters || entry.GetConstructor(Type.EmptyTypes) == null)
                throw new InvalidOperationException($"热更入口须实现 {typeof(TEntry).FullName} 并提供公开无参构造函数：{name}。");
            return (TEntry)Activator.CreateInstance(entry);
        }

#if UNITY_EDITOR
        private static Func<byte[], Assembly> DefaultAssemblyLoader => null;
#else
        private static Func<byte[], Assembly> DefaultAssemblyLoader => Assembly.Load;
#endif

#if ENABLE_IL2CPP && !UNITY_EDITOR
        private static Action<byte[]> DefaultMetadataLoader => bytes =>
        {
            var result = RuntimeApi.LoadMetadataForAOTAssembly(bytes, HomologousImageMode.SuperSet);
            if (result != LoadImageErrorCode.OK && result != LoadImageErrorCode.HOMOLOGOUS_ASSEMBLY_HAS_LOADED)
                throw new InvalidOperationException($"HybridCLR 元数据加载返回 {result}。");
        };
#else
        private static Action<byte[]> DefaultMetadataLoader => null;
#endif

        /// <summary>保存已校验的程序集字节和用于诊断的资源地址。</summary>
        private readonly struct AssemblyPayload
        {
            public AssemblyPayload(string key, byte[] bytes)
            {
                Key = key;
                Bytes = bytes;
            }

            public string Key { get; }
            public byte[] Bytes { get; }
        }
    }
}
