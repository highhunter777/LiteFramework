using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace LiteFramework.Gameplay.Gas.Core
{
    /// <summary>记录显式标签和层级匹配计数，并在计数变化时通知监听者。</summary>
    public sealed class GameplayTagCountContainer
    {
        private readonly Dictionary<GameplayTag, int> _explicit = new();
        private readonly Dictionary<GameplayTag, int> _matching = new();
        private readonly ReadOnlyDictionary<GameplayTag, int> _counts;
        private bool _disposed;

        public GameplayTagCountContainer(GameplayTagRegistry registry)
        {
            Registry = registry ?? throw new ArgumentNullException(nameof(registry));
            _counts = new ReadOnlyDictionary<GameplayTag, int>(_explicit);
        }

        public GameplayTagRegistry Registry { get; }
        public event Action<GameplayTag, int> TagCountChanged;
        internal event Action Changed;
        public IReadOnlyDictionary<GameplayTag, int> ExplicitCounts { get { EnsureOpen(); return _counts; } }

        public int GetExplicitCount(GameplayTag tag)
        {
            EnsureOpen();
            Registry.Validate(tag);
            return Count(_explicit, tag);
        }

        public int GetCount(GameplayTag tag)
        {
            EnsureOpen();
            Registry.Validate(tag);
            return Count(_matching, tag);
        }

        public bool HasTag(GameplayTag tag) => GetCount(tag) > 0;

        public void AddTag(GameplayTag tag) => Update(tag, 1);

        public bool RemoveTag(GameplayTag tag)
        {
            if (GetExplicitCount(tag) == 0) return false;
            Update(tag, -1);
            return true;
        }

        internal void Close()
        {
            _explicit.Clear();
            _matching.Clear();
            TagCountChanged = null;
            Changed = null;
            _disposed = true;
        }

        private void Update(GameplayTag tag, int delta)
        {
            EnsureOpen();
            Registry.Validate(tag);
            ApplyCount(tag, delta);
            Changed?.Invoke();
            Notify(tag);
        }

        internal void ChangeTags(ReadOnlySpan<GameplayTag> tags, bool add, Action refresh)
        {
            foreach (GameplayTag tag in tags)
            {
                if (add || Count(_explicit, tag) > 0)
                    ApplyCount(tag, add ? 1 : -1);
            }
            refresh();
            foreach (GameplayTag tag in tags) Notify(tag);
        }

        private void ApplyCount(GameplayTag tag, int delta)
        {
            GameplayTag[] path = Registry.Path(tag);
            UpdateCount(_explicit, tag, delta);
            foreach (GameplayTag ancestor in path) UpdateCount(_matching, ancestor, delta);
        }

        private void Notify(GameplayTag tag)
        {
            foreach (GameplayTag ancestor in Registry.Path(tag))
                TagCountChanged?.Invoke(ancestor, Count(_matching, ancestor));
        }

        private static int Count(Dictionary<GameplayTag, int> counts, GameplayTag tag) =>
            counts.TryGetValue(tag, out int count) ? count : 0;

        private static void UpdateCount(Dictionary<GameplayTag, int> counts, GameplayTag tag, int delta)
        {
            int count = checked(Count(counts, tag) + delta);
            if (count == 0) counts.Remove(tag);
            else counts[tag] = count;
        }

        private void EnsureOpen()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(GameplayTagCountContainer));
        }
    }
}
