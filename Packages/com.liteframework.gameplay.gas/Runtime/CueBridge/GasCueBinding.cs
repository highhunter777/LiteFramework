using System;
using LiteFramework.Core.Asset;
using LiteFramework.Gameplay.Gas.Core;

namespace LiteFramework.Gameplay.Gas.CueBridge
{
    /// <summary>将玩法标签映射到特效地址、音效标识和持续播放策略。</summary>
    public readonly struct GasCueBinding
    {
        public GasCueBinding(GameplayTag cueTag, AssetKey vfxAssetKey = default, string audioCueId = null,
            bool stopOnRemoved = true)
        {
            if (!cueTag.IsValid) throw new ArgumentException("提示标签无效。", nameof(cueTag));
            if (!vfxAssetKey.IsValid && string.IsNullOrWhiteSpace(audioCueId))
                throw new ArgumentException("必须提供至少一种媒体资源。");
            CueTag = cueTag;
            VfxAssetKey = vfxAssetKey;
            AudioCueId = audioCueId;
            StopOnRemoved = stopOnRemoved;
        }

        public GameplayTag CueTag { get; }
        public AssetKey VfxAssetKey { get; }
        public string AudioCueId { get; }
        public bool StopOnRemoved { get; }
    }
}
