namespace LiteFramework.Audio.Core.Contracts
{
    /// <summary>定义可独立控制音量和静音的总线。</summary>
    public enum AudioBus
    {
        Master,
        Bgm,
        Sfx,
        Ui,
        Voice
    }
}
