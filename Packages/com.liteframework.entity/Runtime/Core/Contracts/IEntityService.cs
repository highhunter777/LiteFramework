using System;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Entity.Core.Contracts
{
    /// <summary>管理实体的生成、查询及分组回收。</summary>
    public interface IEntityService : IDisposable
    {
        int ActiveCount { get; }
        ValueTask<EntityHandle> SpawnAsync(EntityDescriptor descriptor, object context = null, CancellationToken ct = default);
        bool Despawn(EntityHandle handle);
        int DespawnGroup(string group);
        int DespawnAll();
        bool TryGetView(EntityHandle handle, out IEntityView view);
        bool TryGetView<TView>(EntityHandle handle, out TView view) where TView : class, IEntityView;
    }
}
