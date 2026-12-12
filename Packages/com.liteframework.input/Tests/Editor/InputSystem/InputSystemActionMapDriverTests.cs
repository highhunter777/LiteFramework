using System;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace LiteFramework.Input.InputSystem.Tests
{
    /// <summary>验证输入资产映射的互斥切换和改键持久化格式。</summary>
    public sealed class InputSystemActionMapDriverTests
    {
        private InputActionAsset _asset;
        private InputActionMap _game;
        private InputActionMap _menu;
        private InputAction _jump;
        private InputSystemActionMapDriver _driver;

        [SetUp]
        public void SetUp()
        {
            _asset = ScriptableObject.CreateInstance<InputActionAsset>();
            _game = new InputActionMap("game");
            _menu = new InputActionMap("menu");
            _jump = _game.AddAction("jump", binding: "<Keyboard>/space");
            _menu.AddAction("back", binding: "<Keyboard>/escape");
            _asset.AddActionMap(_game);
            _asset.AddActionMap(_menu);
            _driver = new InputSystemActionMapDriver(_asset);
        }

        [TearDown]
        public void TearDown()
        {
            _asset.Disable();
            Object.DestroyImmediate(_asset);
        }

        [Test]
        public void SwitchingMapsLeavesOnlyTheTargetEnabled()
        {
            _asset.Enable();
            _driver.SetActiveMap("game");
            Assert.That(_game.enabled, Is.True);
            Assert.That(_menu.enabled, Is.False);
            _driver.SetActiveMap("menu");
            Assert.That(_game.enabled, Is.False);
            Assert.That(_menu.enabled, Is.True);
            _driver.DisableAll();
            Assert.That(_asset.enabled, Is.False);
        }

        [Test]
        public void MissingMapDisablesInputAndWarns()
        {
            _asset.Enable();
            LogAssert.Expect(LogType.Warning, "输入资产中未找到动作映射：missing。");
            _driver.SetActiveMap("missing");
            Assert.That(_asset.enabled, Is.False);
            Assert.Throws<ArgumentException>(() => _driver.SetActiveMap(""));
        }

        [Test]
        public void BindingOverrideRoundTripsAndResets()
        {
            _jump.ApplyBindingOverride(0, "<Keyboard>/enter");
            string json = _driver.SaveBindingOverridesJson();
            _driver.ResetBindingOverrides();
            Assert.That(_jump.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/space"));
            _driver.LoadBindingOverridesJson(json);
            Assert.That(_jump.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/enter"));
            _driver.LoadBindingOverridesJson(string.Empty);
            Assert.That(_jump.bindings[0].effectivePath, Is.EqualTo("<Keyboard>/space"));
        }
    }
}
