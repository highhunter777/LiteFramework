using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Scene;
using LiteFramework.Core.Vfs;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityScene = UnityEngine.SceneManagement.Scene;

namespace LiteFramework.Unity.Scene
{
    /// <summary>
    /// 通过 Unity 场景管理器切换场景并跟踪叠加场景。
    /// </summary>
    public sealed class UnitySceneService : ISceneService, IDisposable
    {
        private readonly Dictionary<string, UnityScene> _additive = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _pending = new(StringComparer.OrdinalIgnoreCase);
        private bool _disposed;

        public Task LoadSingleAsync(AssetKey key, IProgress<float> progress = null, CancellationToken ct = default) =>
            LoadAsync(key, LoadSceneMode.Single, progress, ct);

        public Task LoadAdditiveAsync(AssetKey key, IProgress<float> progress = null, CancellationToken ct = default) =>
            LoadAsync(key, LoadSceneMode.Additive, progress, ct);

        private async Task LoadAsync(AssetKey key, LoadSceneMode mode, IProgress<float> progress, CancellationToken ct)
        {
            ThrowIfDisposed();
            ct.ThrowIfCancellationRequested();
            string path = ResolveBuildScene(key);
            if (_additive.TryGetValue(path, out var previous) && !previous.isLoaded) _additive.Remove(path);
            if (_additive.ContainsKey(path) || !_pending.Add(path))
                throw new InvalidOperationException($"Scene '{key}' is already managed by this service.");

            UnityScene loaded = default;
            void OnSceneLoaded(UnityScene scene, LoadSceneMode loadedMode)
            {
                if (loadedMode == mode && string.Equals(scene.path, path, StringComparison.OrdinalIgnoreCase))
                    loaded = scene;
            }

            SceneManager.sceneLoaded += OnSceneLoaded;
            try
            {
                var operation = SceneManager.LoadSceneAsync(path, mode);
                if (operation == null) throw new InvalidOperationException($"Scene '{key}' could not be loaded.");

                Task finished = WaitForCompletion(operation);
                try
                {
                    if (progress != null)
                    {
                        progress.Report(0f);
                        float last = 0f;
                        while (!finished.IsCompleted && !operation.isDone && !ct.IsCancellationRequested && !_disposed)
                        {
                            await Task.Yield();
                            float value = Mathf.Clamp01(operation.progress / 0.9f);
                            if (value > last && value < 1f)
                            {
                                last = value;
                                progress.Report(value);
                            }
                        }
                    }
                }
                finally
                {
                    await finished;
                    if (mode == LoadSceneMode.Additive && loaded.IsValid() && loaded.isLoaded)
                    {
                        if (_disposed || ct.IsCancellationRequested) await UnloadSceneAsync(loaded);
                        else _additive.Add(path, loaded);
                    }
                }

                ct.ThrowIfCancellationRequested();
                ThrowIfDisposed();
                progress?.Report(1f);
            }
            finally
            {
                SceneManager.sceneLoaded -= OnSceneLoaded;
                _pending.Remove(path);
            }
        }

        public async Task UnloadAdditiveAsync(AssetKey key, CancellationToken ct = default)
        {
            ThrowIfDisposed();
            ct.ThrowIfCancellationRequested();
            string path = ResolveBuildScene(key);
            if (!_additive.TryGetValue(path, out var scene) || !scene.isLoaded)
                throw new InvalidOperationException($"Scene '{key}' is not loaded by this service.");
            if (!_pending.Add(path)) throw new InvalidOperationException($"Scene '{key}' already has an operation in progress.");
            try
            {
                await UnloadSceneAsync(scene);
                _additive.Remove(path);
            }
            finally { _pending.Remove(path); }
            ct.ThrowIfCancellationRequested();
        }

        public void ReleaseAll()
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var pair in _additive)
            {
                if (!_pending.Contains(pair.Key) && pair.Value.isLoaded && SceneManager.loadedSceneCount > 1)
                    SceneManager.UnloadSceneAsync(pair.Value);
            }
            _additive.Clear();
        }

        public void Dispose() => ReleaseAll();

        private static string ResolveBuildScene(AssetKey key)
        {
            if (!key.IsValid) throw new ArgumentException("场景地址不能为空。", nameof(key));
            string normalized = new SafeRelativePath(key.Value).Value;
            string match = null;
            for (int index = 0; index < SceneManager.sceneCountInBuildSettings; index++)
            {
                string path = SceneUtility.GetScenePathByBuildIndex(index);
                if (string.Equals(path, normalized, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(Path.ChangeExtension(path, null), normalized, StringComparison.OrdinalIgnoreCase))
                    return path;
                if (!string.Equals(Path.GetFileNameWithoutExtension(path), normalized, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (match != null) throw new ArgumentException($"Scene name '{key}' is ambiguous. Use its full path.", nameof(key));
                match = path;
            }
            return match ?? throw new ArgumentException($"Scene '{key}' is unavailable in Build Settings.", nameof(key));
        }

        private static Task UnloadSceneAsync(UnityScene scene)
        {
            var operation = SceneManager.UnloadSceneAsync(scene);
            if (operation == null) throw new InvalidOperationException($"Scene '{scene.path}' could not be unloaded.");
            return WaitForCompletion(operation);
        }

        private static Task WaitForCompletion(AsyncOperation operation)
        {
            if (operation.isDone) return Task.CompletedTask;
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            operation.completed += _ => completion.TrySetResult(true);
            return completion.Task;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UnitySceneService));
        }
    }
}
