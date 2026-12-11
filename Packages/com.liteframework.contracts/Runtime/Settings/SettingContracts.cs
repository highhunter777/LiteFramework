// Responsibility: Defines typed settings and persistence operations.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Contracts.Settings
{
    public interface ISetting<T>
    {
        string Key { get; }
        T Value { get; set; }
        event Action<T> Changed;
    }
    public interface ISettingService
    {
        bool IsDirty { get; }
        ISetting<T> Get<T>(string key, T defaultValue = default);
        void Load();
        void Save();
        Task LoadAsync(CancellationToken ct = default);
        Task SaveAsync(CancellationToken ct = default);
        void SaveIfDirty();
        Task SaveIfDirtyAsync(CancellationToken ct = default);
    }
}
