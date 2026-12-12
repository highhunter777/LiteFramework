using LiteFramework.Core.Asset;

using System;

namespace LiteFramework.Entity.Core
{
    /// <summary>描述实体视图的资源键、生命周期分组和池容量。</summary>
    public sealed class EntityDescriptor
    {
        public const string DefaultGroup = "Default";
        public const int DefaultMaxIdle = 32;

        public EntityDescriptor(AssetKey entityKey, string group = DefaultGroup, int maxIdle = DefaultMaxIdle)
        {
            if (!entityKey.IsValid) throw new ArgumentException("实体键不能为空。", nameof(entityKey));
            if (string.IsNullOrWhiteSpace(group)) throw new ArgumentException("实体分组不能为空。", nameof(group));
            if (maxIdle < 0) throw new ArgumentOutOfRangeException(nameof(maxIdle));
            EntityKey = entityKey;
            Group = group;
            MaxIdle = maxIdle;
        }

        public AssetKey EntityKey { get; }
        public string Group { get; }
        public int MaxIdle { get; }
    }
}
