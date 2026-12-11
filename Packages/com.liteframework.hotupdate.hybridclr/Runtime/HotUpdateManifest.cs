using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace LiteFramework.HotUpdate.HybridClr
{
    /// <summary>记录 AOT 元数据和按依赖顺序排列的热更程序集。</summary>
    [Serializable]
    public sealed class HotUpdateManifest
    {
        public const string DefaultFileName = "HotUpdateManifest.json";

        public AssemblyFile[] AotMetadataAssemblies = Array.Empty<AssemblyFile>();
        public AssemblyFile[] HotUpdateAssemblies = Array.Empty<AssemblyFile>();

        public static HotUpdateManifest Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new InvalidDataException("热更清单为空。");
            var manifest = new HotUpdateManifest { AotMetadataAssemblies = null, HotUpdateAssemblies = null };
            try { JsonUtility.FromJsonOverwrite(json, manifest); }
            catch (ArgumentException error) { throw new InvalidDataException("热更清单 JSON 无效。", error); }
            if (manifest.AotMetadataAssemblies == null || manifest.HotUpdateAssemblies == null)
                throw new InvalidDataException("热更清单必须包含 AOT 和热更程序集列表。");

            ValidateFiles(manifest.AotMetadataAssemblies);
            ValidateFiles(manifest.HotUpdateAssemblies);
            return manifest;
        }

        internal static string ComputeSha256(byte[] content)
        {
            using var sha256 = SHA256.Create();
            return BitConverter.ToString(sha256.ComputeHash(content)).Replace("-", "").ToLowerInvariant();
        }

        internal static void VerifySha256(AssemblyFile file, byte[] content)
        {
            if (!string.Equals(file.Sha256, ComputeSha256(content), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"程序集 SHA-256 校验失败：{file.FileName}。");
        }

        internal static bool IsFileName(string value) =>
            !string.IsNullOrWhiteSpace(value) && value == value.Trim() &&
            value != "." && value != ".." &&
            value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
            value.IndexOfAny(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }) < 0;

        private static void ValidateFiles(IEnumerable<AssemblyFile> files)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                if (file == null || !IsFileName(file.FileName) ||
                    !file.FileName.EndsWith(".dll.bytes", StringComparison.OrdinalIgnoreCase) ||
                    file.FileName.Length == ".dll.bytes".Length)
                    throw new InvalidDataException("程序集文件名必须为有效的 *.dll.bytes 文件名。");
                if (!names.Add(file.FileName))
                    throw new InvalidDataException($"清单包含重复的程序集文件：{file.FileName}。");
                if (!string.IsNullOrEmpty(file.Sha256) &&
                    (file.Sha256.Length != 64 || !Array.TrueForAll(file.Sha256.ToCharArray(), Uri.IsHexDigit)))
                    throw new InvalidDataException($"程序集 SHA-256 格式无效：{file.FileName}。");
            }
        }

        /// <summary>记录单个程序集导出文件的名称和可选 SHA-256 摘要。</summary>
        [Serializable]
        public sealed class AssemblyFile
        {
            public string FileName;
            public string Sha256;
        }
    }
}
