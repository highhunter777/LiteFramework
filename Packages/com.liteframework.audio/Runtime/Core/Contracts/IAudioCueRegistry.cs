using System.Collections.Generic;

namespace LiteFramework.Audio.Core.Contracts
{
    /// <summary>注册和查询以标识符索引的音效描述符。</summary>
    public interface IAudioCueRegistry
    {
        void Register(AudioCueDescriptor cue, bool overwrite = false);
        void RegisterRange(IEnumerable<AudioCueDescriptor> cues, bool overwrite = false);
        bool TryGet(string cueId, out AudioCueDescriptor cue);
    }
}
