// Responsibility: Provides LogFields primitives for the LiteFramework core.
using System;
using System.Collections.Generic;

namespace LiteFramework.Core.Logging
{
    /// <summary>一个字符串或整数结构化字段；名称在快照内唯一。</summary>
    public readonly struct LogField
    {
        public string Name { get; }
        public string Text { get; }
        public long Number { get; }
        public bool IsNumber { get; }

        public LogField(string name, string value)
        {
            Name = ValidateName(name); Text = value ?? string.Empty; Number = 0; IsNumber = false;
        }

        public LogField(string name, long value)
        {
            Name = ValidateName(name); Text = string.Empty; Number = value; IsNumber = true;
        }

        private static string ValidateName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("字段名称不能为空", nameof(name));
            return name;
        }
    }

    /// <summary>拥有字段副本的不可变快照；scope 中同名字段覆盖外层。</summary>
    public sealed class LogFields
    {
        public static readonly LogFields Empty = new LogFields(Array.Empty<LogField>());
        private readonly LogField[] _fields;
        public int Count => _fields.Length;
        public LogField this[int index] => _fields[index];

        public LogFields(params LogField[] fields)
        {
            if (fields == null) throw new ArgumentNullException(nameof(fields));
            _fields = (LogField[])fields.Clone();
            for (int i = 0; i < _fields.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(_fields[i].Name)) throw new ArgumentException("无效字段", nameof(fields));
                for (int j = 0; j < i; j++)
                    if (_fields[i].Name == _fields[j].Name) throw new ArgumentException("字段名称重复", nameof(fields));
            }
        }

        public bool TryGetValue(string name, out LogField value)
        {
            for (int i = 0; i < _fields.Length; i++)
                if (string.Equals(name, _fields[i].Name, StringComparison.Ordinal)) { value = _fields[i]; return true; }
            value = default;
            return false;
        }

        internal static LogFields Overlay(LogFields outer, LogFields inner)
        {
            if (inner == null || inner.Count == 0) return outer ?? Empty;
            if (outer == null || outer.Count == 0) return inner;
            var fields = new List<LogField>(outer.Count + inner.Count);
            for (int i = 0; i < outer.Count; i++)
                if (!inner.TryGetValue(outer[i].Name, out _)) fields.Add(outer[i]);
            for (int i = 0; i < inner.Count; i++) fields.Add(inner[i]);
            return new LogFields(fields.ToArray());
        }
    }
}
