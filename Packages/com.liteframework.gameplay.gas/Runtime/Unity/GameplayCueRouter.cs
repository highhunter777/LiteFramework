using System;
using System.Collections.Generic;
using LiteFramework.Gameplay.Gas.Core;

namespace LiteFramework.Gameplay.Gas.Unity
{
    /// <summary>将宿主提示分发到精确标签或最近的已注册父标签。</summary>
    public sealed class GameplayCueRouter : IDisposable
    {
        private readonly AbilitySystemCore _system;
        private readonly GameplayTagRegistry _registry;
        private readonly Dictionary<GameplayTag, Action<GameplayCueEvent>> _listeners = new();
        private bool _disposed;

        public GameplayCueRouter(AbilitySystemCore system)
        {
            _system = system ?? throw new ArgumentNullException(nameof(system));
            _registry = system.Tags.Registry;
            _system.CueTriggered += Route;
        }

        public void Register(GameplayTag tag, Action<GameplayCueEvent> listener)
        {
            Validate(tag, listener);
            _listeners.TryGetValue(tag, out Action<GameplayCueEvent> existing);
            _listeners[tag] = existing + listener;
        }

        public void Unregister(GameplayTag tag, Action<GameplayCueEvent> listener)
        {
            if (_disposed) return;
            Validate(tag, listener);
            if (!_listeners.TryGetValue(tag, out Action<GameplayCueEvent> existing)) return;
            existing -= listener;
            if (existing == null) _listeners.Remove(tag);
            else _listeners[tag] = existing;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _system.CueTriggered -= Route;
            _listeners.Clear();
        }

        private void Route(GameplayCueEvent cue)
        {
            GameplayTag tag = cue.CueTag;
            string name = tag.Name;
            while (true)
            {
                if (_listeners.TryGetValue(tag, out Action<GameplayCueEvent> listener))
                {
                    listener(cue);
                    return;
                }

                int separator = name.LastIndexOf('.');
                if (separator < 0) return;
                name = name.Substring(0, separator);
                if (!_registry.TryGet(name, out tag)) return;
            }
        }

        private void Validate(GameplayTag tag, Action<GameplayCueEvent> listener)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(GameplayCueRouter));
            if (!_registry.MatchesTag(tag, tag)) throw new ArgumentException("提示标签不属于当前宿主。", nameof(tag));
            if (listener == null) throw new ArgumentNullException(nameof(listener));
        }
    }
}
