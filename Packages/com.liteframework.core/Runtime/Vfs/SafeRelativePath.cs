using System;

namespace LiteFramework.Core.Vfs
{
    /// <summary>
    /// 校验并保存可在虚拟根目录内使用的相对路径。
    /// </summary>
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
