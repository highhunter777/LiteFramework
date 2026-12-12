namespace LiteFramework.Audio.Core.Contracts
{
    /// <summary>表示播放位置的三维世界坐标。</summary>
    public readonly struct AudioPosition
    {
        public AudioPosition(float x, float y, float z)
        {
            X = AudioValues.Finite(x, nameof(x));
            Y = AudioValues.Finite(y, nameof(y));
            Z = AudioValues.Finite(z, nameof(z));
        }

        public float X { get; }
        public float Y { get; }
        public float Z { get; }
    }
}
