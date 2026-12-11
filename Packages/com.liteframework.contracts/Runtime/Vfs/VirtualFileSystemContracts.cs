// Responsibility: Defines virtual file operations and portable relative paths.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Errors;

namespace LiteFramework.Contracts.Vfs
{
    public static class VfsErrorCodes
    {
        public static readonly ErrorCode NotFound = new ErrorCode("vfs.not-found");
        public static readonly ErrorCode IoFailure = new ErrorCode("vfs.io-failure");
    }

    public interface IPathProvider { string RootPath { get; } }
    public interface IDiskSpaceProbe { long AvailableBytes { get; } }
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

    public readonly struct SafeRelativePath
    {
        public SafeRelativePath(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("A relative path is required.", nameof(value));
            string normalized = value.Replace('\\', '/');
            foreach (string segment in normalized.Split('/'))
                ValidateSegment(segment, nameof(value));
            Value = normalized;
        }
        public string Value { get; }
        public override string ToString() => Value;
        private static void ValidateSegment(string segment, string paramName)
        {
            if (segment.Length == 0 || segment.EndsWith(".", StringComparison.Ordinal) ||
                segment.EndsWith(" ", StringComparison.Ordinal))
                throw new ArgumentException("Path contains an empty or ambiguous segment.", paramName);
            foreach (char character in segment)
            {
                if (character < 32 || "<>:\"|?*".IndexOf(character) >= 0)
                    throw new ArgumentException("Path contains an invalid character.", paramName);
            }
            string name = segment.Split('.')[0].TrimEnd().ToUpperInvariant();
            if (name == "CON" || name == "PRN" || name == "AUX" || name == "NUL" ||
                name == "CONIN$" || name == "CONOUT$" ||
                (name.Length == 4 && (name.StartsWith("COM", StringComparison.Ordinal) ||
                 name.StartsWith("LPT", StringComparison.Ordinal)) && "123456789¹²³".IndexOf(name[3]) >= 0))
                throw new ArgumentException("Path contains a reserved device name.", paramName);
        }
    }
}
