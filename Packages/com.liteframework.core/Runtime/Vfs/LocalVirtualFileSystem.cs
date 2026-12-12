using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Logging;
using LiteFramework.Core.Errors;

[assembly: InternalsVisibleTo("LiteFramework.Core.Tests")]

namespace LiteFramework.Core.Vfs
{
    /// <summary>
    /// 在本地根目录内提供虚拟文件访问与可用空间查询。
    /// </summary>
    public sealed class LocalVirtualFileSystem : IVirtualFileSystem, IDiskSpaceProbe, IDisposable
    {
        private readonly string _root;
        private readonly ILogger _logger;
        private readonly Action<string, string, string> _replaceFile;
        private volatile bool _disposed;

        public LocalVirtualFileSystem(IPathProvider provider, ILogger logger = null)
            : this(provider, logger, File.Replace) { }

        internal LocalVirtualFileSystem(IPathProvider provider, ILogger logger, Action<string, string, string> replaceFile)
        {
            if (provider == null) throw new ArgumentNullException(nameof(provider));
            if (replaceFile == null) throw new ArgumentNullException(nameof(replaceFile));
            _logger = logger;
            _replaceFile = replaceFile;
            _root = Path.GetFullPath(provider.RootPath);
            Directory.CreateDirectory(_root);
        }

        public long AvailableBytes
        {
            get
            {
                ThrowIfDisposed();
                switch (Environment.OSVersion.Platform)
                {
                    case PlatformID.Win32NT:
                    case PlatformID.Unix:
                    case PlatformID.MacOSX:
                        try { return new DriveInfo(Path.GetPathRoot(_root)).AvailableFreeSpace; }
                        catch (Exception error) when (IsIoFailure(error) || error is NotSupportedException ||
                            error is ArgumentException || error is NotImplementedException || error is System.Security.SecurityException)
                        {
                            return -1;
                        }
                    default:
                        return -1;
                }
            }
        }

        public bool FileExists(string path) => File.Exists(Resolve(path));
        public bool DirectoryExists(string path) => Directory.Exists(Resolve(path));
        public void CreateDirectory(string path) => Directory.CreateDirectory(Resolve(path));

        public byte[] ReadBytes(string path)
        {
            string target = Resolve(path);
            return Read(target, File.ReadAllBytes);
        }

        public string ReadText(string path)
        {
            string target = Resolve(path);
            return Read(target, File.ReadAllText);
        }

        public async ValueTask<byte[]> ReadBytesAsync(string path, CancellationToken ct = default)
        {
            string target = Resolve(path);
            return await ReadAsync(target, File.ReadAllBytesAsync, ct).ConfigureAwait(false);
        }

        public async ValueTask<string> ReadTextAsync(string path, CancellationToken ct = default)
        {
            string target = Resolve(path);
            return await ReadAsync(target, File.ReadAllTextAsync, ct).ConfigureAwait(false);
        }

        public void WriteText(string path, string text) => WriteBytes(path, Encoding.UTF8.GetBytes(text ?? throw new ArgumentNullException(nameof(text))));
        public Task WriteTextAsync(string path, string text, CancellationToken ct = default)
            => WriteBytesAsync(path, Encoding.UTF8.GetBytes(text ?? throw new ArgumentNullException(nameof(text))), ct);

        public void WriteBytes(string path, byte[] bytes)
        {
            string target = Resolve(path);
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            string temporary = CreateTemporaryPath(target);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.WriteAllBytes(temporary, bytes);
                Commit(temporary, target);
            }
            catch (Exception ex) when (IsIoFailure(ex))
            {
                throw Failure(VfsErrorCodes.IoFailure, target, ex);
            }
            finally { RemoveTemporary(temporary); }
        }

        public async Task WriteBytesAsync(string path, byte[] bytes, CancellationToken ct = default)
        {
            string target = Resolve(path);
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            ct.ThrowIfCancellationRequested();
            string temporary = CreateTemporaryPath(target);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                await File.WriteAllBytesAsync(temporary, bytes, ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                Commit(temporary, target);
            }
            catch (Exception ex) when (IsIoFailure(ex))
            {
                throw Failure(VfsErrorCodes.IoFailure, target, ex);
            }
            finally { RemoveTemporary(temporary); }
        }

        public IReadOnlyList<string> EnumerateFiles(string path, string searchPattern = "*")
        {
            string directory = Resolve(path);
            if (string.IsNullOrEmpty(searchPattern) || searchPattern.IndexOfAny(new[] { '/', '\\', ':' }) >= 0)
                throw new ArgumentException("Use a file name pattern.", nameof(searchPattern));
            if (!Directory.Exists(directory)) return Array.Empty<string>();
            string[] files = Directory.GetFiles(directory, searchPattern);
            for (int i = 0; i < files.Length; i++)
                files[i] = Path.GetRelativePath(_root, files[i]).Replace('\\', '/');
            return files;
        }

        public bool DeleteFile(string path)
        {
            string target = Resolve(path);
            if (!File.Exists(target)) return false;
            File.Delete(target);
            return true;
        }

        public bool DeleteDirectory(string path, bool recursive = false)
        {
            string target = Resolve(path);
            if (!Directory.Exists(target)) return false;
            Directory.Delete(target, recursive);
            return true;
        }

        public void Dispose() => _disposed = true;

        private string Resolve(string path)
        {
            ThrowIfDisposed();
            string relative = new SafeRelativePath(path).Value;
            string current = _root;
            foreach (string segment in relative.Split('/'))
            {
                current = Path.Combine(current, segment);
                try
                {
                    if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                        throw new ArgumentException("Virtual paths cannot cross filesystem links.", nameof(path));
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
            return current;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(LocalVirtualFileSystem));
        }

        private static T Read<T>(string target, Func<string, T> read)
        {
            try { return read(target); }
            catch (Exception ex) when (IsIoFailure(ex)) { throw ReadFailure(target, ex); }
        }

        private static async Task<T> ReadAsync<T>(string target, Func<string, CancellationToken, Task<T>> read, CancellationToken ct)
        {
            try { return await read(target, ct).ConfigureAwait(false); }
            catch (Exception ex) when (IsIoFailure(ex)) { throw ReadFailure(target, ex); }
        }

        private static LiteException ReadFailure(string target, Exception ex)
            => Failure(ex is FileNotFoundException || ex is DirectoryNotFoundException ? VfsErrorCodes.NotFound : VfsErrorCodes.IoFailure, target, ex);

        private static LiteException Failure(ErrorCode code, string target, Exception ex)
            => new LiteException(code, $"File operation failed for '{target}'.", ex,
                code == VfsErrorCodes.NotFound ? ErrorKind.NotFound :
                ex is UnauthorizedAccessException ? ErrorKind.PermissionDenied : ErrorKind.Unavailable);

        private static bool IsIoFailure(Exception ex) => ex is IOException || ex is UnauthorizedAccessException;
        private static string CreateTemporaryPath(string target) => target + "." + Guid.NewGuid().ToString("N") + ".tmp";

        private void Commit(string temporary, string target)
        {
            if (!File.Exists(target))
            {
                try { File.Move(temporary, target); return; }
                catch (IOException) when (File.Exists(target)) { }
            }
            try { _replaceFile(temporary, target, null); }
            catch (NotSupportedException)
            {
                // 部分 Android 文件系统不支持替换，改用删除后移动。
                File.Delete(target);
                File.Move(temporary, target);
            }
        }

        private void RemoveTemporary(string path)
        {
            try { File.Delete(path); }
            catch (Exception ex) when (IsIoFailure(ex))
            {
                _logger?.Write(LogLevel.Warning, "Could not remove a temporary file.", ex);
            }
        }
    }
}
