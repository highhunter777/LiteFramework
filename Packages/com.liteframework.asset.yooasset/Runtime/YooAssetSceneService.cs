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
        private readonly CancellationTokenSource _lifetime = new();
        private SceneHandle _single;
        private Task _active = Task.CompletedTask;
        private Task _disposal;
        private bool _disposed;

        public YooAssetSceneService(YooAssetPackageHost host) =>
            _host = host ?? throw new ArgumentNullException(nameof(host));

        public Task LoadSingleAsync(AssetKey key, IProgress<float> progress = null, CancellationToken ct = default) =>
            StartLoad(key, true, progress, ct);

        public Task LoadAdditiveAsync(AssetKey key, IProgress<float> progress = null, CancellationToken ct = default) =>
            StartLoad(key, false, progress, ct);

        private Task StartLoad(AssetKey key, bool replace, IProgress<float> progress, CancellationToken ct)
        {
            CheckIdle(ct);
            return _active = LoadAsync(ResolveScene(key), replace, progress, ct);
        }

        private async Task LoadAsync(AssetInfo info, bool replace, IProgress<float> progress, CancellationToken ct)
        {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
            ct = cancellation.Token;
            await Task.Yield();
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
                progress?.Report(0f);
                if (progress != null)
                {
                    float last = 0f;
                    while (!finished.IsCompleted && !ct.IsCancellationRequested)
                    {
                        await Task.Yield();
                        if (ct.IsCancellationRequested || !handle.IsValid) break;
                        float current = Mathf.Clamp01(handle.Progress);
                        if (current > last && current < 1f)
                        {
                            last = current;
                            progress.Report(current);
                        }
                    }
                }

                await finished;
                ct.ThrowIfCancellationRequested();
                if (!IsLoaded(handle) || handle.Status != EOperationStatus.Succeeded)
                    throw new LiteException(new ErrorCode("yooasset.scene-load-failed"),
                        $"场景加载失败：{path}。{(handle.IsValid ? handle.Error : string.Empty)}", kind: ErrorKind.Unavailable);

                if (replace)
                {
                    UnityScene candidate = handle.SceneObject;
                    if (!handle.ActivateScene()) throw new InvalidOperationException($"无法设为活动场景：{path}。");
                    await UnloadOtherScenesAsync(candidate);
                    _single = handle;
                    committed = true;
                    _additive.Clear();
                }
                else
                {
                    _additive.Add(path, handle);
                    committed = true;
                }

                ct.ThrowIfCancellationRequested();
                progress?.Report(1f);
            }
            finally
            {
                if (!committed)
                {
                    if (!ShouldSkipSceneUnload) await finished;
                    await ReleaseHandleAsync(handle, ShouldSkipSceneUnload);
                }
            }
        }

        public Task UnloadAdditiveAsync(AssetKey key, CancellationToken ct = default)
        {
            CheckIdle(ct);
            string path = ResolveScene(key).AssetPath;
            if (!_additive.TryGetValue(path, out var handle) || !IsLoaded(handle))
                throw new InvalidOperationException($"该场景未由此服务叠加加载：{key}。");
            return _active = UnloadTrackedAsync(path, handle, ct);
        }

        private async Task UnloadTrackedAsync(string path, SceneHandle handle, CancellationToken ct)
        {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct, _lifetime.Token);
            await Task.Yield();
            await UnloadAsync(handle, path);
            _additive.Remove(path);
            cancellation.Token.ThrowIfCancellationRequested();
        }

        public void ReleaseAll() => Dispose();

        public ValueTask DisposeAsync()
        {
            if (_disposal == null)
            {
                _disposed = true;
                _disposal = ReleaseAfterActiveOperationAsync();
            }
            return new ValueTask(_disposal);
        }

        public async void Dispose()
        {
            try { await DisposeAsync(); }
            catch (Exception error) { Debug.LogException(error); }
        }

        private bool ShouldSkipSceneUnload => _host.IsQuitting || !YooAssets.IsInitialized;

        private async Task ReleaseAfterActiveOperationAsync()
        {
            _lifetime.Cancel();
            if (_active.IsCompleted || !ShouldSkipSceneUnload)
            {
                try { await _active; }
                catch (Exception) { /* 原始操作的调用方负责处理其结果，关闭时继续回收场景。 */ }
            }

            _active = Task.CompletedTask;
            _lifetime.Dispose();
            var failures = new List<Exception>();
            bool skipUnload = ShouldSkipSceneUnload;
            foreach (SceneHandle handle in _additive.Values)
                await ReleaseTrackedHandleAsync(handle, failures, skipUnload);
            _additive.Clear();
            await ReleaseTrackedHandleAsync(_single, failures, skipUnload);
            _single = null;
            if (failures.Count > 0) throw new AggregateException(failures);
        }

        private static async Task ReleaseTrackedHandleAsync(SceneHandle handle, List<Exception> failures, bool skipUnload)
        {
            try { await ReleaseHandleAsync(handle, skipUnload); }
            catch (Exception error) { failures.Add(error); }
        }

        private static async Task ReleaseHandleAsync(SceneHandle handle, bool skipUnload)
        {
            if (handle == null || !handle.IsValid) return;
            try
            {
                if (skipUnload || !YooAssets.IsInitialized || !IsLoaded(handle)) return;
                // Unity 要求始终保留至少一个已加载场景。
                if (SceneManager.loadedSceneCount <= 1) SceneManager.CreateScene("LiteFramework Empty Scene");
                await UnloadAsync(handle, handle.GetAssetInfo().AssetPath);
            }
            finally
            {
                if (YooAssets.IsInitialized && handle.IsValid) handle.Release();
            }
        }

        private AssetInfo ResolveScene(AssetKey key)
        {
            if (!key.IsValid) throw new ArgumentException("场景地址不能为空。", nameof(key));
            var info = _host.Package.GetAssetInfo(key.Value);
            if (!info.IsValid || !info.AssetPath.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                throw new LiteException(AssetErrorCodes.NotFound, $"场景不可用：{key}。{info.Error}", kind: ErrorKind.NotFound);
            return info;
        }

        private static bool IsLoaded(SceneHandle handle) =>
            handle != null && handle.IsValid && handle.SceneObject.IsValid() && handle.SceneObject.isLoaded;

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
