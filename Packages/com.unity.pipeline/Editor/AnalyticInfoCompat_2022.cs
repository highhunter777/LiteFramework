// ─────────────────────────────────────────────────────────────────────────────
// 2022.3 兼容 shim（本地补丁，2026-09-15，非上游文件）
// 原因：com.unity.pipeline@0.7.0-exp.1 面向 Unity 6000.0，其 Editor 程序集用到三处
//       Unity 6 才有的编辑器分析 API，而 2022.3 编辑器内均不存在（已实测）：
//         ① UnityEngine.Analytics.IAnalytic（含嵌套 IData）
//         ② UnityEngine.Analytics.AnalyticInfoAttribute
//         ③ UnityEditor.EditorAnalytics.SendAnalytic(IAnalytic)（2022.3 只有 SendEventWithLimit 系列）
// 作用：① ② 以同名同构类型补齐；③ 在 PipelineAnalytics.cs 内以 #if 置空（见该文件 s_Send）。
//       分析上报在 2022.3 下不生效——它只是遥测，**不影响 Pipeline 服务/命令能力**。
// 说明：Unity 6 编译时本文件整体被 #if 排除，不干扰上游原包。
// ─────────────────────────────────────────────────────────────────────────────
#if !UNITY_6000_0_OR_NEWER
using System;

namespace UnityEngine.Analytics
{
    /// <summary>Unity 6 的编辑器分析接口（2022.3 shim）。</summary>
    public interface IAnalytic
    {
        bool TryGatherData(out IData data, out Exception error);

        /// <summary>事件数据载体（2022.3 shim）。</summary>
        public interface IData { }
    }

    /// <summary>Unity 6 的编辑器分析特性（2022.3 shim；构造参数名需与调用处命名参数一致）。</summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class AnalyticInfoAttribute : Attribute
    {
        public AnalyticInfoAttribute(string eventName, string vendorKey, int maxEventsPerHour, int maxNumberOfElements)
        {
            EventName = eventName;
            VendorKey = vendorKey;
            MaxEventsPerHour = maxEventsPerHour;
            MaxNumberOfElements = maxNumberOfElements;
        }

        public string EventName { get; }
        public string VendorKey { get; }
        public int MaxEventsPerHour { get; }
        public int MaxNumberOfElements { get; }
        public int Version { get; set; } = 1;
    }
}
#endif
