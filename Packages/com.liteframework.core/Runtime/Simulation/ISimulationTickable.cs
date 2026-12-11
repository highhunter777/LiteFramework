// Responsibility: Defines the fixed-step update contract for deterministic simulation systems.
namespace LiteFramework.Core.Simulation
{
    /// <summary>
    /// 纯 C# 确定性逻辑模块接口（由 FixedStepClock / SimulationRunner 统一驱动）。
    /// </summary>
    public interface ISimulationTickable
    {
        /// <summary>推进一个固定逻辑时间步（确定性常量 fixedDt，严禁在内部读 Unity Time.deltaTime）。</summary>
        void Tick(float fixedDt);
    }
}
