// Responsibility: Defines text and binary serializers and JSON file operations.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using LiteFramework.Contracts.Vfs;
using LiteFramework.Core.Errors;

namespace LiteFramework.Contracts.Serialization
{
    public interface ITextSerializer
    {
        string Serialize<T>(T value);
        /// <summary>Malformed or unsupported data is reported as a FormatException.</summary>
        T Deserialize<T>(string text);
    }
    public interface IBinarySerializer
    {
        byte[] Serialize<T>(T value);
        T Deserialize<T>(byte[] bytes);
    }
    public static class VirtualFileSystemSerializationExtensions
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
            try { return serializer.Deserialize<T>(await files.ReadTextAsync(path, ct).ConfigureAwait(false)); }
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
            try { return (true, serializer.Deserialize<T>(await files.ReadTextAsync(path, ct).ConfigureAwait(false))); }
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
