using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Errors;
using LiteFramework.Core.Scene;
using UnityEngine;
using UnityEngine.SceneManagement;
using YooAsset;
using UnityScene = UnityEngine.SceneManagement.Scene;

namespace LiteFramework.Asset.YooAsset
{
    /// <summary>加载 YooAsset 场景并跟踪叠加场景，取消时回收候选场景。</summary>
    public sealed class YooAssetSceneService : ISceneService, IAsyncDisposable, IDisposable
    {
        private readonly YooAssetPackageHost _host;
        private readonly Dictionary<string, SceneHandle> _additive = new(StringComparer.Ordinal);
        private Task _active = Task.CompletedTask;
        private Task _disposal;
        private bool _disposed;

        public YooAssetSceneService(YooAssetPackageHost host) =>
            _host = host ?? throw new ArgumentNullException(nameof(host));

        public Task LoadSingleAsync(string key, IProgress<float> progress = null, CancellationToken ct = default) =>
            StartLoad(key, true, progress, ct);

        public Task LoadAdditiveAsync(string key, IProgress<float> progress = null, CancellationToken ct = default) =>
            StartLoad(key, false, progress, ct);

        private Task StartLoad(string key, bool replace, IProgress<float> progress, CancellationToken ct)
        {
            CheckIdle(ct);
            return _active = LoadAsync(ResolveScene(key), replace, progress, ct);
        }

        private async Task LoadAsync(AssetInfo info, bool replace, IProgress<float> progress, CancellationToken ct)
        {
            await Task.Yield();
            ThrowIfDisposed();
            ct.ThrowIfCancellationRequested();
            string path = info.AssetPath;
            if (_additive.TryGetValue(path, out var previous) && IsLoaded(previous))
                throw new InvalidOperationException($"该场景已由此服务加载：{path}。");
            _additive.Remove(path);

            var handle = _host.Package.LoadSceneAsync(info, LoadSceneMode.Additive);
            Task finished = handle.AsTask(CancellationToken.None);
            bool committed = false;
            try
            {
                Task waiting = ct.CanBeCanceled ? handle.AsTask(ct) : finished;
                progress?.Report(0f);
                if (progress != null)
                {
                    float last = 0f;
                    while (!waiting.IsCompleted && !_disposed)
                    {
                        await Task.Yield();
                        if (!handle.IsValid) break;
                        float current = Mathf.Clamp01(handle.Progress);
                        if (current > last && current < 1f)
                        {
                            last = current;
                            progress.Report(current);
                        }
                    }
                }

                await waiting;
                ct.ThrowIfCancellationRequested();
                ThrowIfDisposed();
                if (!IsLoaded(handle) || handle.Status != EOperationStatus.Succeeded)
                    throw new LiteException(new ErrorCode("yooasset.scene-load-failed"),
                        $"场景加载失败：{path}。{(handle.IsValid ? handle.Error : string.Empty)}", kind: ErrorKind.Unavailable);

                if (replace)
                {
                    UnityScene candidate = handle.SceneObject;
                    if (!handle.ActivateScene()) throw new InvalidOperationException($"无法设为活动场景：{path}。");
                    committed = true;
                    await UnloadOtherScenesAsync(candidate);
                    _additive.Clear();
                }
                else
                {
                    _additive.Add(path, handle);
                    committed = true;
                }

                progress?.Report(1f);
            }
            finally
            {
                if (!committed)
                {
                    await finished;
                    if (IsLoaded(handle)) await UnloadAsync(handle, path);
                    else if (handle.IsValid) handle.Release();
                }
            }
        }

        public Task UnloadAdditiveAsync(string key, CancellationToken ct = default)
        {
            CheckIdle(ct);
            string path = ResolveScene(key).AssetPath;
            if (!_additive.TryGetValue(path, out var handle) || !IsLoaded(handle))
                throw new InvalidOperationException($"该场景未由此服务叠加加载：{key}。");
            return _active = UnloadTrackedAsync(path, handle, ct);
        }

        private async Task UnloadTrackedAsync(string path, SceneHandle handle, CancellationToken ct)
        {
            await UnloadAsync(handle, path);
            _additive.Remove(path);
            ct.ThrowIfCancellationRequested();
        }

        public void ReleaseAll() => Dispose();

        public ValueTask DisposeAsync()
        {
            _disposed = true;
            return new ValueTask(_disposal ??= ReleaseAfterActiveOperationAsync());
        }

        public async void Dispose()
        {
            try { await DisposeAsync(); }
            catch (Exception error) { Debug.LogException(error); }
        }

        private async Task ReleaseAfterActiveOperationAsync()
        {
            try { await _active; }
            catch (Exception) { /* 原始操作的调用方负责处理其结果，关闭时继续回收场景。 */ }

            List<Exception> failures = null;
            foreach (var entry in _additive)
            {
                if (!IsLoaded(entry.Value) || SceneManager.loadedSceneCount <= 1) continue;
                try { await UnloadAsync(entry.Value, entry.Key); }
                catch (Exception error) { (failures ??= new List<Exception>()).Add(error); }
            }
            _additive.Clear();
            if (failures != null) throw new AggregateException(failures);
        }

        private AssetInfo ResolveScene(string key)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("场景地址不能为空。", nameof(key));
            var info = _host.Package.GetAssetInfo(key);
            if (!info.IsValid || !info.AssetPath.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                throw new LiteException(AssetErrorCodes.NotFound, $"场景不可用：{key}。{info.Error}", kind: ErrorKind.NotFound);
            return info;
        }

        private static bool IsLoaded(SceneHandle handle) =>
            handle.IsValid && handle.SceneObject.IsValid() && handle.SceneObject.isLoaded;

        private static async Task UnloadAsync(SceneHandle handle, string path)
        {
            var operation = handle.UnloadSceneAsync();
            await operation.AsTask(CancellationToken.None);
            operation.RequireSuccess($"场景卸载失败：{path}");
        }

        private static async Task UnloadOtherScenesAsync(UnityScene candidate)
        {
            var previous = new List<UnityScene>();
            for (int index = 0; index < SceneManager.sceneCount; ++index)
            {
                UnityScene scene = SceneManager.GetSceneAt(index);
                if (scene != candidate && scene.isLoaded) previous.Add(scene);
            }

            foreach (UnityScene scene in previous)
            {
                if (!scene.isLoaded) continue;
                var operation = SceneManager.UnloadSceneAsync(scene);
                if (operation == null) throw new InvalidOperationException($"无法卸载场景：{scene.path}。");
                if (operation.isDone) continue;

                var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                operation.completed += _ => completion.TrySetResult(true);
                await completion.Task;
            }
        }

        private void CheckIdle(CancellationToken ct)
        {
            ThrowIfDisposed();
            ct.ThrowIfCancellationRequested();
            if (!_active.IsCompleted) throw new InvalidOperationException("已有场景操作正在执行。");
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(YooAssetSceneService));
        }
    }
}
