// Responsibility: Defines single and additive scene operations.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Contracts.Scene
{
    public interface ISceneService
    {
        float Progress { get; }
        Task LoadSingleAsync(string key, CancellationToken ct = default);
        Task UnloadSingleAsync(string key, CancellationToken ct = default);
        Task LoadAdditiveAsync(string key, CancellationToken ct = default);
        Task UnloadAdditiveAsync(string key, CancellationToken ct = default);
        void ReleaseAll();
    }
}
