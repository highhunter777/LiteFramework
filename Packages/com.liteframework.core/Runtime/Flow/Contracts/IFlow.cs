using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Core.Flow
{
    /// <summary>
    /// 定义流程节点的标识和生命周期回调。
    /// </summary>
    public interface IFlow<TId>
    {
        TId Id { get; }
        ValueTask OnEnterAsync(CancellationToken ct);
        ValueTask OnExitAsync(CancellationToken ct);
    }
}
