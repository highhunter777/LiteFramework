using System;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Core.Settings
{
    /// <summary>
    /// 暴露单项设置的当前值和变更通知。
    /// </summary>
    public interface ISetting<T>
    {
        string Key { get; }
        T Value { get; set; }
        event Action<T> Changed;
    }

    /// <summary>
    /// 定义设置注册、加载与持久化操作。
    /// </summary>
    public interface ISettingService
    {
        bool IsDirty { get; }
        ISetting<T> Get<T>(string key, T defaultValue = default);
        void Load();
        Task LoadAsync(CancellationToken ct = default);
        void Save();
        Task SaveAsync(CancellationToken ct = default);
        void SaveIfDirty();
        Task SaveIfDirtyAsync(CancellationToken ct = default);
    }
}
