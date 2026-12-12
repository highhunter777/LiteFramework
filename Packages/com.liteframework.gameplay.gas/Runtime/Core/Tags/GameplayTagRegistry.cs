using System;
using System.Collections.Generic;

namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>显式注册标签及其父级，并缓存从自身到根的匹配路径。</summary>
    public sealed class GameplayTagRegistry
    {
        private readonly Dictionary<string, GameplayTag> _tags = new(StringComparer.Ordinal);
        private readonly List<GameplayTag[]> _paths = new();

        public GameplayTag Register(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                throw new ArgumentException("标签名不能为空。", nameof(name));
            if (_tags.TryGetValue(name, out GameplayTag existing)) return existing;

            string[] segments = name.Split('.');
            foreach (string segment in segments)
                if (segment.Length == 0 || segment.Trim() != segment)
                    throw new ArgumentException("标签层级不能为空或带有首尾空白。", nameof(name));

            GameplayTag tag = default;
            int end = 0;
            foreach (string segment in segments)
            {
                end += segment.Length;
                string fullName = name.Substring(0, end);
                if (!_tags.TryGetValue(fullName, out GameplayTag registered))
                {
                    GameplayTag[] parents = tag.IsValid ? Path(tag) : Array.Empty<GameplayTag>();
                    registered = new GameplayTag(this, _paths.Count + 1, fullName);
                    var path = new GameplayTag[parents.Length + 1];
                    path[0] = registered;
                    Array.Copy(parents, 0, path, 1, parents.Length);
                    _paths.Add(path);
                    _tags.Add(fullName, registered);
                }

                tag = registered;
                end++;
            }
            return tag;
        }

        public bool TryGet(string name, out GameplayTag tag) => _tags.TryGetValue(name, out tag);

        public bool MatchesTag(GameplayTag tag, GameplayTag parent)
        {
            if (tag.Registry != this || parent.Registry != this) return false;
            foreach (GameplayTag candidate in Path(tag))
                if (candidate == parent) return true;
            return false;
        }

        internal GameplayTag[] Path(GameplayTag tag) => _paths[tag.Id - 1];

        internal void Validate(GameplayTag tag)
        {
            if (tag.Registry != this)
                throw new ArgumentException("标签必须来自当前注册表。", nameof(tag));
        }
    }
}
