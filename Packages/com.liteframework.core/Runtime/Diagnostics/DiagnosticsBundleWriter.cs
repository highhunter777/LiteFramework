// Responsibility: Provides DiagnosticsBundleWriter primitives for the LiteFramework core.
using System.Globalization;
using System.Text;
using System;
using System.Collections.Generic;
using System.IO;

namespace LiteFramework.Core.Diagnostics
{
    /// <summary>
    /// 诊断环共享缺省（命令审计 / FSM 审计 / 日志回放三环同容量）：
    /// HUD 与控制台都按 32 条对齐展示，三处各自写 32 会静默分叉。
    /// </summary>
    public static class DiagnosticsDefaults
    {
        /// <summary>诊断环容量（最近 N 条）。</summary>
        public const int AuditRingCapacity = 32;
    }

    /// <summary>
    /// JSON 字符串转义单源（结构化日志 / 现场包共用）：控制字符走 \uXXXX，常用控制符走短转义。
    /// </summary>
    public static class JsonText
    {
        /// <summary>转义写入（不加引号；null/空串不写）。</summary>
        public static void AppendEscaped(StringBuilder sb, string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
        }

        /// <summary>写带引号的完整 JSON 字符串（转义规则同 <see cref="AppendEscaped"/>；null = 空串）。</summary>
        public static void AppendQuoted(StringBuilder sb, string value)
        {
            sb.Append('"');
            AppendEscaped(sb, value ?? string.Empty);
            sb.Append('"');
        }
    }

    /// <summary>现场包的一个文本材料；文件名限包目录直属文件。</summary>
    public readonly struct DiagnosticsTextFile
    {
        public string Name { get; }
        public string Text { get; }

        public DiagnosticsTextFile(string name, string text)
        {
            Name = name;
            Text = text;
        }
    }

    /// <summary>把调用方材料写入独立现场目录；IO 失败清理目录并返回 null。</summary>
    public sealed class DiagnosticsBundleWriter
    {
        private const int MaxLabelCharacters = 32;
        private const int DirectorySuffixCharacters = 8;
        private readonly string _rootDirectory;

        public DiagnosticsBundleWriter(string rootDirectory)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory))
                throw new ArgumentException("现场包根目录必填", nameof(rootDirectory));
            _rootDirectory = Path.GetFullPath(rootDirectory);
        }

        /// <summary>材料在调用时复制；文件名重复或越出包目录属于调用错误。</summary>
        public string Write(string label, DateTime capturedAtUtc, IReadOnlyList<DiagnosticsTextFile> files)
        {
            if (files == null) throw new ArgumentNullException(nameof(files));
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var snapshot = new DiagnosticsTextFile[files.Count];
            for (int i = 0; i < snapshot.Length; i++)
            {
                DiagnosticsTextFile file = files[i];
                string name = file.Name;
                if (string.IsNullOrWhiteSpace(name) || name == "." || name == ".." ||
                    name.EndsWith(" ", StringComparison.Ordinal) || name.EndsWith(".", StringComparison.Ordinal) ||
                    name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    name.IndexOf('/') >= 0 || name.IndexOf('\\') >= 0 || name.IndexOf(':') >= 0)
                    throw new ArgumentException("材料必须使用有效的直属文件名", nameof(files));
                if (!names.Add(name))
                    throw new ArgumentException("材料文件名不得重复", nameof(files));
                snapshot[i] = file;
            }

            string directory = null;
            try
            {
                Directory.CreateDirectory(_rootDirectory);
                string safeLabel = Sanitize(string.IsNullOrEmpty(label) ? "diagnostics" : label);
                string name = string.Format(CultureInfo.InvariantCulture, "diag-{0:yyyyMMdd-HHmmssfff}-{1}-{2}",
                    capturedAtUtc, safeLabel, Guid.NewGuid().ToString("N").Substring(0, DirectorySuffixCharacters));
                directory = Path.Combine(_rootDirectory, name);
                Directory.CreateDirectory(directory);
                for (int i = 0; i < snapshot.Length; i++)
                    File.WriteAllText(Path.Combine(directory, snapshot[i].Name), snapshot[i].Text ?? string.Empty);
                return directory;
            }
            catch
            {
                if (directory != null)
                {
                    try { Directory.Delete(directory, true); } catch { }
                }
                return null;
            }
        }

        private static string Sanitize(string value)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            var chars = value.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
                if (Array.IndexOf(invalid, chars[i]) >= 0 || chars[i] == ':') chars[i] = '_';
            string text = new string(chars);
            return text.Length <= MaxLabelCharacters ? text : text.Substring(0, MaxLabelCharacters);
        }
    }
}
