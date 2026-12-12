using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Settings;
using LiteFramework.Input.Core.Contracts;
using NUnit.Framework;

namespace LiteFramework.Input.Core.Tests
{
    /// <summary>验证输入拦截、上下文、映射和改键设置的纯逻辑。</summary>
    public sealed class InputCoreTests
    {
        [Test]
        public void EarliestActiveRuleWinsAndLocksAreReferenceCounted()
        {
            var blocker = new InputBlocker();
            var first = new InputBlockerKey("first", "优先拦截");
            var second = new InputBlockerKey("second", "后注册");
            bool condition = false;
            using var firstRegistration = blocker.RegisterCondition(first, () => condition);
            using var secondRegistration = blocker.RegisterCondition(second, () => true);
            using var a = blocker.AcquireBlock(first);
            using var b = blocker.AcquireBlock(first);

            Assert.That(blocker.Evaluate(), Is.True);
            Assert.That(blocker.BlockedBy, Is.EqualTo(first));
            Assert.That(blocker.BlockedBy.Value.Reason, Is.EqualTo(first.Reason));
            a.Dispose();
            a.Dispose();
            Assert.That(blocker.Evaluate(), Is.True);
            Assert.That(blocker.BlockedBy, Is.EqualTo(first));
            b.Dispose();
            Assert.That(blocker.Evaluate(), Is.True);
            Assert.That(blocker.BlockedBy, Is.EqualTo(second));
            condition = true;
            blocker.Evaluate();
            Assert.That(blocker.BlockedBy, Is.EqualTo(first));
        }

        [Test]
        public void DuplicateNamesAndOverflowFailAndOldTokensSurviveClear()
        {
            var blocker = new InputBlocker(1);
            var key = new InputBlockerKey("modal");
            using var original = blocker.RegisterCondition(key, () => true);
            Assert.Throws<InvalidOperationException>(() => blocker.RegisterCondition(new InputBlockerKey("modal", "重名"), () => false));
            Assert.Throws<InvalidOperationException>(() => blocker.AcquireBlock(new InputBlockerKey("other")));

            blocker.Clear();
            Assert.That(blocker.IsBlocked, Is.False);
            using var replacement = blocker.AcquireBlock(key);
            original.Dispose();
            Assert.That(blocker.Count, Is.EqualTo(1));
            Assert.That(blocker.Evaluate(), Is.True);
            replacement.Dispose();
            Assert.That(blocker.Evaluate(), Is.False);
            Assert.That(blocker.BlockedBy, Is.Null);
            Assert.That(blocker.Count, Is.Zero);
        }

        [Test]
        public void EvaluateDoesNotAllocate()
        {
            var blocker = new InputBlocker();
            using var registration = blocker.RegisterCondition(new InputBlockerKey("conditional"), () => true);
            blocker.Evaluate();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++) blocker.Evaluate();
            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.That(after, Is.EqualTo(before));
        }

        [Test]
        public void ContextTokensCanBeReleasedOutOfOrder()
        {
            var stack = new InputContextStack();
            var changes = new List<string>();
            stack.ActiveContextChanged += changes.Add;
            using var game = stack.PushContext("game");
            using var menu = stack.PushContext("menu");
            using var overlay = stack.PushContext("overlay");
            menu.Dispose();
            menu.Dispose();
            Assert.That(stack.ActiveContext, Is.EqualTo("overlay"));
            Assert.That(stack.Depth, Is.EqualTo(2));
            overlay.Dispose();
            Assert.That(stack.ActiveContext, Is.EqualTo("game"));
            game.Dispose();
            Assert.That(stack.ActiveContext, Is.Null);
            Assert.That(stack.Depth, Is.Zero);
            Assert.That(changes, Is.EqualTo(new[] { "game", "menu", "overlay", "game", null }));
        }

        [Test]
        public void RefreshDisablesBlockedInputAndRestoresTheSameMapOnce()
        {
            var stack = new InputContextStack();
            var blocker = new InputBlocker();
            var driver = new Driver();
            using var router = new InputRouter(stack, blocker, driver);
            using var game = stack.PushContext("game");
            router.Refresh();
            router.Refresh();
            using (blocker.AcquireBlock(new InputBlockerKey("modal")))
            {
                router.Refresh();
                router.Refresh();
                Assert.That(driver.ActiveMap, Is.Null);
            }
            router.Refresh();
            router.Refresh();
            Assert.That(driver.ActiveMap, Is.EqualTo("game"));
            Assert.That(driver.Switches, Is.EqualTo(2));
            Assert.That(driver.Disables, Is.EqualTo(1));
            game.Dispose();
            router.Refresh();
            router.Dispose();
            Assert.That(driver.Disables, Is.EqualTo(2));
            Assert.Throws<ObjectDisposedException>(router.Refresh);
        }

        [Test]
        public void BinderReadsWritesPersistsAndResets()
        {
            var settings = new Settings();
            var driver = new Driver();
            var binder = new InputRebindSettingsBinder(settings, driver);
            Assert.That(settings.Binding.Key, Is.EqualTo(InputRebindSettingsBinder.DefaultKey));

            settings.Binding.Value = "{\"saved\":1}";
            binder.LoadFromSettings();
            Assert.That(driver.Json, Is.EqualTo(settings.Binding.Value));

            driver.Json = "{\"saved\":2}";
            binder.SaveToSettings();
            Assert.That(settings.Binding.Value, Is.EqualTo(driver.Json));
            Assert.That(settings.Saves, Is.EqualTo(1));

            binder.Reset();
            Assert.That(driver.Json, Is.Empty);
            Assert.That(settings.Binding.Value, Is.Empty);
            Assert.That(settings.Saves, Is.EqualTo(2));
            driver.Json = "旧配置";
            binder.LoadFromSettings();
            Assert.That(driver.Json, Is.Empty);
        }

        private sealed class Driver : IInputActionMapDriver
        {
            public string ActiveMap;
            public string Json;
            public int Switches;
            public int Disables;
            public void SetActiveMap(string mapName) { ActiveMap = mapName; Switches++; }
            public void DisableAll() { ActiveMap = null; Disables++; }
            public string SaveBindingOverridesJson() => Json;
            public void LoadBindingOverridesJson(string json) => Json = json;
            public void ResetBindingOverrides() => Json = string.Empty;
        }

        private sealed class Settings : ISettingService
        {
            public BindingSetting Binding;
            public int Saves;
            public bool IsDirty => true;
            public ISetting<T> Get<T>(string key, T defaultValue = default)
            {
                Binding ??= new BindingSetting(key, (string)(object)defaultValue);
                return (ISetting<T>)(object)Binding;
            }
            public void Load() => throw new NotSupportedException();
            public Task LoadAsync(CancellationToken ct = default) => throw new NotSupportedException();
            public void Save() => Saves++;
            public Task SaveAsync(CancellationToken ct = default) => throw new NotSupportedException();
            public void SaveIfDirty() => Save();
            public Task SaveIfDirtyAsync(CancellationToken ct = default) => throw new NotSupportedException();
        }

        private sealed class BindingSetting : ISetting<string>
        {
            private string _value;
            public BindingSetting(string key, string value) { Key = key; _value = value; }
            public string Key { get; }
            public string Value
            {
                get => _value;
                set { _value = value; Changed?.Invoke(value); }
            }
            public event Action<string> Changed;
        }
    }
}
