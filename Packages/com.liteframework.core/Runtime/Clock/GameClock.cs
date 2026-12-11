// Responsibility: Provides GameClock primitives for the LiteFramework core.
using System;
using System.Collections;
using System.Collections.Generic;
using LiteFramework.Core.Diagnostics;

namespace LiteFramework.Core.Clock
{
    public interface IGameClock : ITickable, IModuleStats
    {
        float TimeScale { get; set; }        // 变速（0.2 慢动作 / 2 加速）
        bool Paused { get; set; }            // 暂停：全停（连 UI 时钟也停？否——分层见下）
        float Now { get; }                   // 游戏时间累计（受变速/暂停影响）
        float ScaledDelta { get; }           // 本帧游戏时间增量：供后两件消费，避免各自反算变速

        
    }
    // ---- 标记子接口:身份由接口表达——注入点拿混即编译错误 ----。
    public interface IWorldClock : IGameClock { }   // 游戏时间:受暂停/时停/变速
    public interface IUIClock : IGameClock { }     // UI 时间:受暂停、不受时停

    public interface ITickable 
    {
        void Tick(float realDelta);   // 真实帧间隔(不缩放)；受变速的时间一律找时钟要(ScaledDelta)
    }

    public interface IWallClock
    {
        DateTime UtcNow { get; }     // 真实时间（UTC）
        long NowMs { get; }          // Unix 毫秒（跨端比对 / 持久化用）
    }

    public sealed class SystemWallClock : IWallClock
    {   // Core 默认实现，DateTime.UtcNow 直通
        public DateTime UtcNow => DateTime.UtcNow;

        /// <summary>Unix 毫秒（1970-01-01T00:00:00Z 起；与 <see cref="IWallClock"/> 契约一致）。</summary>
        public long NowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }

    /// <summary>
    /// 时钟唯一实现(表现层,变步长——确定性归 Sim 的 FrameDriver,见回写 5)。
    /// </summary>
    public class GameClock : IGameClock
    {
        private readonly string _id;
        public GameClock(string id) => _id = id;

        public float TimeScale { get; set; } = 1f;
        public bool Paused { get; set; }
        public float Now { get; private set; }           // 本域时间累计
        public float ScaledDelta { get; private set; }   // 本帧增量:Paused 时为 0

        /// <summary>单帧增量上限:加载/Hitch 的 deltaTime 尖峰被钳制——防定时器集体到期、动画跳变。</summary>
        public float MaxDelta { get; set; } = 0.1f;

        public void Tick(float realDelta)
        {
            if (realDelta > MaxDelta) realDelta = MaxDelta;        // 尖峰钳制
            ScaledDelta = Paused ? 0f : realDelta * TimeScale;
            Now += ScaledDelta;
        }

        public string StatsName => $"Clock.{_id}";
        public void Snapshot(Dictionary<string, string> into)
        {
            into.Clear();
            into["Now"] = Now.ToString("0.0");
            into["TimeScale"] = TimeScale.ToString("0.##");
            into["Paused"] = Paused ? "是" : "否";
            into["本帧增量"] = ScaledDelta.ToString("0.000");
        }
    }
    /// <summary>两个空壳子类:实例在类型上各自满足标记接口,注册即发现各自入列。</summary>
    public sealed class WorldClock : GameClock, IWorldClock { public WorldClock() : base("World") { } }
    public sealed class UIClock : GameClock, IUIClock { public UIClock() : base("UI") { } }
}
