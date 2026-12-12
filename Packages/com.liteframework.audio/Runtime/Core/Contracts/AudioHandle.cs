namespace LiteFramework.Audio.Core.Contracts
{
    /// <summary>标识一次播放，默认值表示未开始播放。</summary>
    public readonly struct AudioHandle
    {
        internal AudioHandle(int id) => Id = id;

        public int Id { get; }
        public bool IsValid => Id > 0;
    }
}
