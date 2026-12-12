using LiteFramework.Core.Asset;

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
        Task LoadSingleAsync(AssetKey key, IProgress<float> progress = null, CancellationToken ct = default);
        Task LoadAdditiveAsync(AssetKey key, IProgress<float> progress = null, CancellationToken ct = default);
        Task UnloadAdditiveAsync(AssetKey key, CancellationToken ct = default);
        void ReleaseAll();
    }
}
