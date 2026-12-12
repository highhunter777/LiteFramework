using LiteFramework.Core.Errors;

namespace LiteFramework.Audio.Core.Contracts
{
    /// <summary>标识音效内容缺失或无法播放的错误。</summary>
    public static class AudioErrorCodes
    {
        public static readonly ErrorCode CueNotRegistered = new("audio.cue-not-registered");
        public static readonly ErrorCode InvalidClip = new("audio.invalid-clip");
    }
}
