using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.UI.Core.Contracts
{
    /// <summary>负责创建、销毁视图以及切换全局输入遮罩。</summary>
    public interface IUiViewBackend
    {
        ValueTask<IUiViewInstance> CreateViewAsync(UiWindowDescriptor descriptor, CancellationToken ct);
        void DestroyView(IUiViewInstance view);
        void SetGlobalInputBlocked(bool blocked);
    }

    /// <summary>提供单个窗口的排序、可见性、交互与转场操作。</summary>
    public interface IUiViewInstance
    {
        object ViewRoot { get; }
        void SetLayerAndOrder(UiLayer layer, int order);
        void SetVisible(bool visible, bool occluded);
        void SetInteractable(bool interactable);
        ValueTask PlayTransitionAsync(UiTransitionPhase phase, CancellationToken ct);
    }

    /// <summary>播放窗口在指定生命周期阶段的转场。</summary>
    public interface IUiTransition
    {
        ValueTask PlayAsync(UiTransitionPhase phase, CancellationToken ct);
    }
}
