using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Core.Boot
{
    /// <summary>
    /// 定义可取消的应用启动步骤。
    /// </summary>
    public interface IBootStep
    {
        string Name { get; }
        float Weight { get; }
        ValueTask ExecuteAsync(CancellationToken ct = default);
    }
}
