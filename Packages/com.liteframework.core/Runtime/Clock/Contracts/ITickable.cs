namespace LiteFramework.Core.Clock
{
    /// <summary>
    /// 接收每帧更新。
    /// </summary>
    public interface ITickable { void Tick(float deltaTime); }
    /// <summary>
    /// 接收每帧更新后的回调。
    /// </summary>
    public interface ILateTickable { void LateTick(float deltaTime); }
    /// <summary>
    /// 接收固定时间步更新。
    /// </summary>
    public interface IFixedTickable { void FixedTick(float deltaTime); }
    /// <summary>
    /// 接收模拟时钟推进的固定步长。
    /// </summary>
    public interface ISimulationTickable { void Tick(float fixedDt); }

    /// <summary>
    /// 记录游戏时间并接收每帧更新。
    /// </summary>
    public interface IGameClock : ITickable
    {
        double TotalSeconds { get; }
        float DeltaSeconds { get; }
        float UnscaledDeltaSeconds { get; }
        float TimeScale { get; set; }
        float MaxDelta { get; set; }
        bool Paused { get; set; }
    }
}
