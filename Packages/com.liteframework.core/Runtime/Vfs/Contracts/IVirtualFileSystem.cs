using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Errors;

namespace LiteFramework.Core.Vfs
{
    /// <summary>
    /// 定义虚拟文件系统使用的错误码。
    /// </summary>
    public static class VfsErrorCodes
    {
        public static readonly ErrorCode NotFound = new ErrorCode("vfs.not-found");
        public static readonly ErrorCode IoFailure = new ErrorCode("vfs.io-failure");
    }

    /// <summary>
    /// 提供虚拟文件系统的根目录。
    /// </summary>
    public interface IPathProvider { string RootPath { get; } }
    /// <summary>
    /// 查询存储可用空间。
    /// </summary>
    public interface IDiskSpaceProbe
    {
        long AvailableBytes { get; }
    }
    /// <summary>
    /// 在虚拟根目录下读写、枚举与删除文件。
    /// </summary>
    public interface IVirtualFileSystem
    {
        bool FileExists(string path);
        byte[] ReadBytes(string path);
        void WriteBytes(string path, byte[] bytes);
        string ReadText(string path);
        void WriteText(string path, string text);
        ValueTask<byte[]> ReadBytesAsync(string path, CancellationToken ct = default);
        Task WriteBytesAsync(string path, byte[] bytes, CancellationToken ct = default);
        ValueTask<string> ReadTextAsync(string path, CancellationToken ct = default);
        Task WriteTextAsync(string path, string text, CancellationToken ct = default);
        IReadOnlyList<string> EnumerateFiles(string path, string searchPattern = "*");
        bool DeleteFile(string path);
        void CreateDirectory(string path);
        bool DirectoryExists(string path);
        bool DeleteDirectory(string path, bool recursive = false);
    }
}
