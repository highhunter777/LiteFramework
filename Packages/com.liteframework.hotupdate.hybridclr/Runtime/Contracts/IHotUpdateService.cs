using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.HotUpdate.HybridClr
{
    /// <summary>按清单准备运行时热更程序集，并创建实现指定契约的入口。</summary>
    public interface IHotUpdateService
    {
        bool IsLoaded { get; }
        IReadOnlyList<Assembly> LoadedAssemblies { get; }
        Task LoadAsync(CancellationToken ct = default);
        TEntry CreateEntry<TEntry>(string entryTypeName = null) where TEntry : class, IHotUpdateEntry;
    }

    /// <summary>接收业务提供的服务上下文并启动热更逻辑。</summary>
    public interface IHotUpdateEntry
    {
        Task StartAsync(IServiceProvider context, CancellationToken ct = default);
    }
}
