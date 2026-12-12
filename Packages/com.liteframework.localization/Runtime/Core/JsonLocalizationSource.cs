using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Localization.Core.Contracts;

namespace LiteFramework.Localization.Core
{
    /// <summary>从异步文本来源读取并解析平铺的 JSON 字符串词表。</summary>
    public sealed class JsonLocalizationSource : ILocalizationSource
    {
        private readonly Func<string, CancellationToken, ValueTask<string>> _loadText;

        public JsonLocalizationSource(Func<string, CancellationToken, ValueTask<string>> loadText)
        {
            _loadText = loadText ?? throw new ArgumentNullException(nameof(loadText));
        }

        public async ValueTask<IReadOnlyDictionary<string, string>> LoadAsync(string locale, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            string json = await _loadText(LocaleCode.Parse(locale), ct);
            ct.ThrowIfCancellationRequested();
            return json == null ? MemoryLocalizationSource.Empty : Parse(json);
        }

        public static IReadOnlyDictionary<string, string> Parse(string json)
        {
            if (json == null) throw new ArgumentNullException(nameof(json));
            return new Parser(json).ReadTable();
        }

        /// <summary>读取只含字符串键和值的 JSON 对象。</summary>
        private sealed class Parser
        {
            private readonly string _json;
            private int _position;

            public Parser(string json)
            {
                _json = json;
                if (json.Length > 0 && json[0] == '\uFEFF') _position++;
            }

            public IReadOnlyDictionary<string, string> ReadTable()
            {
                var table = new Dictionary<string, string>(StringComparer.Ordinal);
                Expect('{');
                if (!Take('}'))
                {
                    do
                    {
                        string key = ReadString();
                        Expect(':');
                        string value = ReadString();
                        if (!table.TryAdd(key, value)) throw Invalid();
                    } while (Take(','));
                    Expect('}');
                }
                SkipWhitespace();
                if (_position != _json.Length) throw Invalid();
                return new ReadOnlyDictionary<string, string>(table);
            }

            private string ReadString()
            {
                Expect('"');
                var value = new StringBuilder();
                while (_position < _json.Length)
                {
                    char c = _json[_position++];
                    if (c == '"') return value.ToString();
                    if (c < ' ') throw Invalid();
                    value.Append(c == '\\' ? ReadEscape() : c);
                }

                throw Invalid();
            }

            private char ReadEscape()
            {
                if (_position >= _json.Length) throw Invalid();
                return _json[_position++] switch
                {
                    '"' => '"', '\\' => '\\', '/' => '/', 'b' => '\b', 'f' => '\f',
                    'n' => '\n', 'r' => '\r', 't' => '\t', 'u' => ReadUnicode(),
                    _ => throw Invalid()
                };
            }

            private char ReadUnicode()
            {
                if (_json.Length - _position < 4 ||
                    !ushort.TryParse(_json.AsSpan(_position, 4), NumberStyles.AllowHexSpecifier,
                        CultureInfo.InvariantCulture, out ushort code)) throw Invalid();
                _position += 4;
                return (char)code;
            }

            private void Expect(char c)
            {
                if (!Take(c)) throw Invalid();
            }

            private bool Take(char c)
            {
                SkipWhitespace();
                if (_position >= _json.Length || _json[_position] != c) return false;
                _position++;
                return true;
            }

            private void SkipWhitespace()
            {
                while (_position < _json.Length && _json[_position] is ' ' or '\t' or '\r' or '\n')
                    _position++;
            }

            private FormatException Invalid() => new($"词表 JSON 在位置 {_position} 无效。");
        }
    }
}
