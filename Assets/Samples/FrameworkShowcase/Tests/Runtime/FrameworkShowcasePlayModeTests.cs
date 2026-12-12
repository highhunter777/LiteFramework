using System.Collections;
using System;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace LiteFramework.Samples.FrameworkShowcase.Tests
{
    /// <summary>贯通组合启动、服务交互、加密派发、存档恢复和有序关停。</summary>
    public sealed class FrameworkShowcasePlayModeTests
    {
        private FrameworkShowcaseAppHost _host;
        private ShowcaseRuntime _runtime;

        /// <summary>启动完整样例并验证每条主要服务链路。</summary>
        [UnityTest]
        public IEnumerator StartupHotReloadLocalizationModalGasNetworkSaveAndShutdown()
        {
            LogAssert.ignoreFailingMessages = false;
            var root = new GameObject("端到端组合根");
            _host = root.AddComponent<FrameworkShowcaseAppHost>();
            yield return WaitFor(() => _host != null && _host.IsStarted && _host.Runtime != null && _host.Runtime.IsReady, "组合启动与加密会话连接");
            _runtime = _host.Runtime;

            long version = _runtime.ConfigVersion;
            Task reload = _runtime.ReloadConfigAsync();
            yield return WaitFor(() => reload.IsCompleted, "配置热刷");
            Assert.That(reload.IsFaulted, Is.False);
            Assert.That(_runtime.ConfigVersion, Is.GreaterThan(version));

            Task locale = _runtime.ToggleLocaleAsync();
            yield return WaitFor(() => locale.IsCompleted, "语言切换");
            Assert.That(_runtime.Locale, Is.EqualTo("en-US"));

            Task open = _runtime.OpenModalAsync();
            yield return WaitFor(() => open.IsCompleted, "MVP 设置弹窗打开与转场");
            Assert.That(open.IsFaulted, Is.False, open.Exception?.ToString());
            Assert.That(_runtime.ActivePointerLeases, Is.EqualTo(1));
            Task close = _runtime.CloseModalAsync();
            yield return WaitFor(() => close.IsCompleted, "MVP 设置弹窗关闭与转场");
            Assert.That(close.IsFaulted, Is.False, close.Exception?.ToString());
            Assert.That(_runtime.ActivePointerLeases, Is.Zero);

            _runtime.ToggleWeakNetwork(true);
            Assert.That(_runtime.WeakNetworkEnabled, Is.True);
            yield return WaitFor(() => _runtime.IsEncryptedSessionConnected, "弱网模式加密会话重连");
            _runtime.ToggleWeakNetwork(false);
            Assert.That(_runtime.WeakNetworkEnabled, Is.False);
            yield return WaitFor(() => _runtime.IsEncryptedSessionConnected, "恢复正常网络会话");

            float health = _runtime.TargetHealth;
            float mana = _runtime.PlayerMana;
            _runtime.SendStrike();
            yield return WaitFor(() => _runtime.NetworkDispatchCount > 0, "网络重击结算，会话=" + _runtime.IsEncryptedSessionConnected + "，最近日志=" + _runtime.LastLog);
            Assert.That(_runtime.TargetHealth, Is.LessThan(health));
            Assert.That(_runtime.PlayerMana, Is.LessThan(mana));
            Assert.That(_runtime.StrikeCooldownActive, Is.True);
            _runtime.SendBurn();
            yield return WaitFor(() => _runtime.BurnStacks == 1, "灼烧应用");
            _runtime.SendBurn();
            yield return WaitFor(() => _runtime.BurnStacks == 2, "灼烧叠层");
            float healthDuringBurn = _runtime.TargetHealth;
            yield return WaitFor(() => _runtime.TargetHealth < healthDuringBurn, "灼烧周期伤害");
            float playerHealth = _runtime.PlayerHealth;
            _runtime.SendCleanse();
            yield return WaitFor(() => _runtime.BurnStacks == 0, "净化驱散");
            Assert.That(_runtime.PlayerHealth, Is.GreaterThan(playerHealth));
            Assert.That(_runtime.CueCount, Is.GreaterThanOrEqualTo(3));

            Task<ShowcaseRuntime.SaveData> save = _runtime.SaveThenRestoreBackupAsync();
            yield return WaitFor(() => save.IsCompleted, "原子存档备份恢复");
            Assert.That(save.IsFaulted, Is.False, save.Exception?.ToString());
            Assert.That(save.Result.TargetHealth, Is.EqualTo(Mathf.RoundToInt(_runtime.TargetHealth)));

            Task shutdown = _host.ShutdownAsync();
            yield return WaitFor(() => shutdown.IsCompleted, "宿主优雅关停");
            Assert.That(_host.IsStarted, Is.False);
            UnityEngine.Object.Destroy(root);
            yield return null;
        }

        private static IEnumerator WaitFor(Func<bool> condition, string operation)
        {
            for (int frame = 0; frame < 600; frame++)
            {
                if (condition()) yield break;
                yield return null;
            }
            Assert.Fail("等待操作超时：" + operation);
        }
    }
}
