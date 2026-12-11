using System;

namespace LiteFramework.UI.Core.Contracts
{
    /// <summary>定义窗口由底到顶的渲染层。</summary>
    public enum UiLayer
    {
        Bottom = 0,
        Window = 1000,
        Popup = 2000,
        Top = 3000,
        System = 4000
    }

    /// <summary>定义窗口对下方窗口的可见性和交互影响。</summary>
    public enum UiWindowMode
    {
        FullScreen,
        Overlay,
        Modal
    }

    /// <summary>定义关闭窗口后视图的保留方式。</summary>
    public enum UiCachePolicy
    {
        Destroy,
        Lru
    }

    /// <summary>定义窗口转场所处的生命周期阶段。</summary>
    public enum UiTransitionPhase
    {
        Enter,
        Exit,
        Pause,
        Resume
    }

    /// <summary>描述窗口资源、渲染层与复用策略。</summary>
    public sealed class UiWindowDescriptor
    {
        public UiWindowDescriptor(string key, string assetAddress, UiLayer layer = UiLayer.Window,
            UiWindowMode mode = UiWindowMode.Overlay, UiCachePolicy cachePolicy = UiCachePolicy.Destroy,
            bool allowMultiple = false, string openCue = null, string closeCue = null)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("窗口键不能为空。", nameof(key));
            if (string.IsNullOrWhiteSpace(assetAddress))
                throw new ArgumentException("资源地址不能为空。", nameof(assetAddress));
            if (!Enum.IsDefined(typeof(UiLayer), layer)) throw new ArgumentOutOfRangeException(nameof(layer));
            if (!Enum.IsDefined(typeof(UiWindowMode), mode)) throw new ArgumentOutOfRangeException(nameof(mode));
            if (!Enum.IsDefined(typeof(UiCachePolicy), cachePolicy))
                throw new ArgumentOutOfRangeException(nameof(cachePolicy));

            Key = key;
            AssetAddress = assetAddress;
            Layer = layer;
            Mode = mode;
            CachePolicy = cachePolicy;
            AllowMultiple = allowMultiple;
            OpenCue = openCue;
            CloseCue = closeCue;
        }

        public string Key { get; }
        public string AssetAddress { get; }
        public UiLayer Layer { get; }
        public UiWindowMode Mode { get; }
        public UiCachePolicy CachePolicy { get; }
        public bool AllowMultiple { get; }
        public string OpenCue { get; }
        public string CloseCue { get; }
    }
}
