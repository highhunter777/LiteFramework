using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Core.Save
{
    /// <summary>
    /// 按存档键保存、读取与删除数据。
    /// </summary>
    public interface ISaveStore
    {
        ValueTask<byte[]> ReadAsync(string key, CancellationToken ct = default);
        Task WriteAtomicAsync(string key, byte[] data, CancellationToken ct = default);
        Task DeleteAsync(string key, CancellationToken ct = default);
    }
}
