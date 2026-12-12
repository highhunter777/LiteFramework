using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Entity.Core.Contracts
{
    /// <summary>接收实体生成和回收通知的表现视图。</summary>
    public interface IEntityView
    {
        void OnBind(EntityHandle handle, object context);
        void OnUnbind();
    }

    /// <summary>管理实体视图的借用、归还和空闲缓存。</summary>
    public interface IEntityViewFactory
    {
        /// <summary>异步借用视图，资源缺失时返回空值。</summary>
        ValueTask<IEntityView> AcquireAsync(EntityDescriptor descriptor, CancellationToken ct);
        void Release(EntityDescriptor descriptor, IEntityView view);
        void ClearPool(string group = null);
    }
}
