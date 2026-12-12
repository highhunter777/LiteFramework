using LiteFramework.Core.Asset;

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteFramework.Audio.Core.Contracts
{
    /// <summary>加载音频资源并提供可复用声道。</summary>
    public interface IAudioBackend
    {
        ValueTask<object> LoadClipAsync(AssetKey assetKey, CancellationToken ct);
        IReadOnlyList<IAudioVoice> GetVoices(AudioBus bus);
        void ReleaseClipCache();
    }
}
