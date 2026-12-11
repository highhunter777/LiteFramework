// Responsibility: Defines atomic storage for game save bytes.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Contracts.Save
{
    public interface ISaveStore
    {
        ValueTask<byte[]> ReadAsync(string key, CancellationToken ct = default);
        Task WriteAtomicAsync(string key, byte[] data, CancellationToken ct = default);
        Task DeleteAsync(string key, CancellationToken ct = default);
    }
}
