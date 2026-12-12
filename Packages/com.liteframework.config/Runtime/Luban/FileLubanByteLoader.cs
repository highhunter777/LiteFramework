using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Config.Luban
{
    /// <summary>从指定目录读取离线二进制配置文件。</summary>
    public sealed class FileLubanByteLoader : ILubanByteLoader
    {
        private readonly string _directory;

        public FileLubanByteLoader(string directory) => _directory = Path.GetFullPath(directory);

        public ValueTask<byte[]> LoadTableBytesAsync(string tableName, CancellationToken ct)
        {
            LubanConfigOptions.ValidateTableName(tableName);
            string path = Path.Combine(_directory, tableName + ".bytes");
            return new ValueTask<byte[]>(File.ReadAllBytesAsync(path, ct));
        }
    }
}
