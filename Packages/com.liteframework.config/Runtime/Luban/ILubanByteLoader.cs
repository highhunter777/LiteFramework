using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Config.Luban
{
    /// <summary>按表名读取二进制配置，返回由调用者持有的字节数组。</summary>
    public interface ILubanByteLoader
    {
        ValueTask<byte[]> LoadTableBytesAsync(string tableName, CancellationToken ct);
    }
}
