using System;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Core.Scene
{
    /// <summary>
    /// 按场景键异步切换、叠加加载与卸载场景。
    /// </summary>
    public interface ISceneService
    {
        Task LoadSingleAsync(string key, IProgress<float> progress = null, CancellationToken ct = default);
        Task LoadAdditiveAsync(string key, IProgress<float> progress = null, CancellationToken ct = default);
        Task UnloadAdditiveAsync(string key, CancellationToken ct = default);
        void ReleaseAll();
    }
}
