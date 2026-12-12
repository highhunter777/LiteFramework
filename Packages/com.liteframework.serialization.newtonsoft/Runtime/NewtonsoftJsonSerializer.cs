using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using System.Text;
using LiteFramework.Core.Serialization;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using UnityEngine;

namespace LiteFramework.Serialization.Newtonsoft
{
    /// <summary>配置 Newtonsoft JSON 格式、循环引用与多态白名单。</summary>
    public sealed class NewtonsoftSerializerOptions
    {
        public bool Indented { get; set; }
        public bool IgnoreCircularReferences { get; set; } = true;
        public IReadOnlyCollection<Type> AllowedTypes { get; set; }
        public bool IncludeUnityConverters { get; set; } = true;
    }

    /// <summary>通过 Newtonsoft 实现文本与 UTF-8 二进制序列化。</summary>
    public sealed class NewtonsoftJsonSerializer : ITextSerializer, IBinarySerializer
    {
        private readonly JsonSerializerSettings _settings;
        public NewtonsoftJsonSerializer(NewtonsoftSerializerOptions options = null)
        {
            options = options ?? new NewtonsoftSerializerOptions();
            _settings = new JsonSerializerSettings
            {
                Formatting = options.Indented ? Formatting.Indented : Formatting.None,
                ReferenceLoopHandling = options.IgnoreCircularReferences ? ReferenceLoopHandling.Ignore : ReferenceLoopHandling.Error,
                TypeNameHandling = options.AllowedTypes == null ? TypeNameHandling.None : TypeNameHandling.Auto,
                SerializationBinder = options.AllowedTypes == null ? null : new WhitelistBinder(options.AllowedTypes)
            };
            if (options.IncludeUnityConverters) UnityNewtonsoftConverters.AddTo(_settings);
        }
        public string Serialize<T>(T value) => JsonConvert.SerializeObject(value, _settings);
        public T Deserialize<T>(string text) => JsonConvert.DeserializeObject<T>(text, _settings);
        byte[] IBinarySerializer.Serialize<T>(T value) => Encoding.UTF8.GetBytes(Serialize(value));
        T IBinarySerializer.Deserialize<T>(byte[] bytes) => Deserialize<T>(Encoding.UTF8.GetString(bytes ?? throw new ArgumentNullException(nameof(bytes))));
        private sealed class WhitelistBinder : ISerializationBinder
        {
            private readonly Dictionary<string, Type> _types = new(StringComparer.Ordinal);
            public WhitelistBinder(IEnumerable<Type> types)
            { foreach (Type type in types) { if (type == null) throw new ArgumentException("类型白名单不能包含空项。", nameof(types)); _types.Add(type.FullName, type); } }
            public Type BindToType(string assemblyName, string typeName) => _types.TryGetValue(typeName, out Type type) ? type : throw new SerializationException("类型不在反序列化白名单中：" + typeName);
            public void BindToName(Type serializedType, out string assemblyName, out string typeName)
            { if (!_types.ContainsKey(serializedType.FullName)) throw new SerializationException("类型不在序列化白名单中：" + serializedType.FullName); assemblyName = null; typeName = serializedType.FullName; }
        }
    }

    /// <summary>注册 Unity 数值结构体 JSON 转换器。</summary>
    public static class UnityNewtonsoftConverters
    {
        public static void AddTo(JsonSerializerSettings settings)
        {
            settings.Converters.Add(new ValueConverter<Vector2>(new[] { "x", "y" }, value => new[] { value.x, value.y }, values => new Vector2(values[0], values[1])));
            settings.Converters.Add(new ValueConverter<Vector3>(new[] { "x", "y", "z" }, value => new[] { value.x, value.y, value.z }, values => new Vector3(values[0], values[1], values[2])));
            settings.Converters.Add(new ValueConverter<Vector4>(new[] { "x", "y", "z", "w" }, value => new[] { value.x, value.y, value.z, value.w }, values => new Vector4(values[0], values[1], values[2], values[3])));
            settings.Converters.Add(new ValueConverter<Quaternion>(new[] { "x", "y", "z", "w" }, value => new[] { value.x, value.y, value.z, value.w }, values => new Quaternion(values[0], values[1], values[2], values[3])));
            settings.Converters.Add(new ValueConverter<Color>(new[] { "r", "g", "b", "a" }, value => new[] { value.r, value.g, value.b, value.a }, values => new Color(values[0], values[1], values[2], values[3])));
            settings.Converters.Add(new ValueConverter<Color32>(new[] { "r", "g", "b", "a" }, value => new[] { (float)value.r, value.g, value.b, value.a }, values => new Color32((byte)values[0], (byte)values[1], (byte)values[2], (byte)values[3])));
            settings.Converters.Add(new ValueConverter<Rect>(new[] { "x", "y", "width", "height" }, value => new[] { value.x, value.y, value.width, value.height }, values => new Rect(values[0], values[1], values[2], values[3])));
            settings.Converters.Add(new ValueConverter<Bounds>(new[] { "centerX", "centerY", "centerZ", "sizeX", "sizeY", "sizeZ" }, value => new[] { value.center.x, value.center.y, value.center.z, value.size.x, value.size.y, value.size.z }, values => new Bounds(new Vector3(values[0], values[1], values[2]), new Vector3(values[3], values[4], values[5]))));
        }
        private sealed class ValueConverter<T> : JsonConverter<T> where T : struct
        {
            private readonly string[] _names;
            private readonly Func<T, float[]> _write;
            private readonly Func<float[], T> _read;
            public ValueConverter(string[] names, Func<T, float[]> write, Func<float[], T> read) { _names = names; _write = write; _read = read; }
            public override void WriteJson(JsonWriter writer, T value, JsonSerializer serializer)
            { float[] values = _write(value); writer.WriteStartObject(); for (int i = 0; i < values.Length; i++) { writer.WritePropertyName(_names[i]); writer.WriteValue(values[i]); } writer.WriteEndObject(); }
            public override T ReadJson(JsonReader reader, Type objectType, T existingValue, bool hasExistingValue, JsonSerializer serializer)
            { var obj = global::Newtonsoft.Json.Linq.JObject.Load(reader); var values = new float[_names.Length]; for (int i = 0; i < values.Length; i++) values[i] = (float)obj[_names[i]]; return _read(values); }
        }
    }
}
