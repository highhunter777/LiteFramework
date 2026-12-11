using System;
using System.Collections.Generic;
using LiteFramework.Audio.Core.Contracts;

namespace LiteFramework.Audio.Core
{
    /// <summary>维护音效配置，并在写入前校验整批重复标识。</summary>
    public sealed class AudioCueRegistry : IAudioCueRegistry
    {
        private readonly Dictionary<string, AudioCueDescriptor> _cues = new(StringComparer.Ordinal);
        private readonly object _gate = new();

        public void Register(AudioCueDescriptor cue, bool overwrite = false)
        {
            if (cue == null) throw new ArgumentNullException(nameof(cue));
            lock (_gate)
            {
                if (!overwrite && _cues.ContainsKey(cue.CueId)) throw Duplicate(cue.CueId);
                _cues[cue.CueId] = cue;
            }
        }

        public void RegisterRange(IEnumerable<AudioCueDescriptor> cues, bool overwrite = false)
        {
            if (cues == null) throw new ArgumentNullException(nameof(cues));
            var batch = new Dictionary<string, AudioCueDescriptor>(StringComparer.Ordinal);
            foreach (AudioCueDescriptor cue in cues)
            {
                if (cue == null) throw new ArgumentException("音效列表不能含有空项。", nameof(cues));
                if (!batch.TryAdd(cue.CueId, cue)) throw Duplicate(cue.CueId);
            }

            lock (_gate)
            {
                if (!overwrite)
                    foreach (string cueId in batch.Keys)
                        if (_cues.ContainsKey(cueId)) throw Duplicate(cueId);

                foreach (var entry in batch) _cues[entry.Key] = entry.Value;
            }
        }

        public bool TryGet(string cueId, out AudioCueDescriptor cue)
        {
            AudioValues.Required(cueId, nameof(cueId));
            lock (_gate) return _cues.TryGetValue(cueId, out cue);
        }

        private static InvalidOperationException Duplicate(string cueId) =>
            new($"音效标识已注册：{cueId}。");
    }
}
