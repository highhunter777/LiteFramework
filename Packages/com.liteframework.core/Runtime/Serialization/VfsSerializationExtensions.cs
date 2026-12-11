using System;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using LiteFramework.Core.Vfs;
using LiteFramework.Core.Errors;

namespace LiteFramework.Core.Serialization
{
    /// <summary>
    /// 通过虚拟文件系统读写序列化对象。
    /// </summary>
    public static class VfsSerializationExtensions
    {
        public static T ReadJson<T>(this IVirtualFileSystem files, ITextSerializer serializer, string path, T fallback = default)
        {
            Validate(files, serializer);
            try { return serializer.Deserialize<T>(files.ReadText(path)); }
            catch (Exception ex) when (IsMissing(ex)) { return fallback; }
        }
        public static void WriteJson<T>(this IVirtualFileSystem files, ITextSerializer serializer, string path, T value)
        {
            Validate(files, serializer);
            files.WriteText(path, serializer.Serialize(value));
        }
        public static bool TryReadJson<T>(this IVirtualFileSystem files, ITextSerializer serializer, string path, out T value)
        {
            Validate(files, serializer);
            try { value = serializer.Deserialize<T>(files.ReadText(path)); return true; }
            catch (Exception ex) when (IsMissing(ex) || ex is FormatException) { value = default; return false; }
        }
        public static async ValueTask<T> ReadJsonAsync<T>(this IVirtualFileSystem files, ITextSerializer serializer, string path, T fallback = default, CancellationToken ct = default)
        {
            Validate(files, serializer);
            ct.ThrowIfCancellationRequested();
            try { return serializer.Deserialize<T>(await files.ReadTextAsync(path, ct)); }
            catch (Exception ex) when (IsMissing(ex)) { return fallback; }
        }
        public static Task WriteJsonAsync<T>(this IVirtualFileSystem files, ITextSerializer serializer, string path, T value, CancellationToken ct = default)
        {
            Validate(files, serializer);
            ct.ThrowIfCancellationRequested();
            return files.WriteTextAsync(path, serializer.Serialize(value), ct);
        }
        public static async ValueTask<(bool Found, T Value)> TryReadJsonAsync<T>(this IVirtualFileSystem files, ITextSerializer serializer, string path, CancellationToken ct = default)
        {
            Validate(files, serializer);
            ct.ThrowIfCancellationRequested();
            try { return (true, serializer.Deserialize<T>(await files.ReadTextAsync(path, ct))); }
            catch (Exception ex) when (IsMissing(ex) || ex is FormatException) { return (false, default); }
        }

        private static bool IsMissing(Exception ex) => ex is FileNotFoundException || ex is DirectoryNotFoundException ||
            ex is LiteException error && error.Code == VfsErrorCodes.NotFound;

        private static void Validate(IVirtualFileSystem files, ITextSerializer serializer)
        {
            if (files == null) throw new ArgumentNullException(nameof(files));
            if (serializer == null) throw new ArgumentNullException(nameof(serializer));
        }
    }
}
