using System;
using LiteFramework.Input.Core.Contracts;
using UnityEngine;
using UnityEngine.InputSystem;

namespace LiteFramework.Input.InputSystem
{
    /// <summary>互斥启用输入资产中的动作映射并管理改键覆盖。</summary>
    public sealed class InputSystemActionMapDriver : IInputActionMapDriver
    {
        private readonly InputActionAsset _asset;

        public InputSystemActionMapDriver(InputActionAsset asset)
        {
            _asset = asset != null ? asset : throw new ArgumentNullException(nameof(asset));
        }

        public void SetActiveMap(string mapName)
        {
            if (string.IsNullOrWhiteSpace(mapName)) throw new ArgumentException("动作映射名称不能为空。", nameof(mapName));
            InputActionMap target = _asset.FindActionMap(mapName);
            foreach (InputActionMap map in _asset.actionMaps)
                if (map != target) map.Disable();

            if (target == null)
            {
                Debug.LogWarning($"输入资产中未找到动作映射：{mapName}。");
                return;
            }
            target.Enable();
        }

        public void DisableAll() => _asset.Disable();
        public string SaveBindingOverridesJson() => _asset.SaveBindingOverridesAsJson();

        public void LoadBindingOverridesJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                ResetBindingOverrides();
                return;
            }
            try { _asset.LoadBindingOverridesFromJson(json); }
            catch (ArgumentException error)
            {
                ResetBindingOverrides();
                Debug.LogWarning($"改键覆盖无法读取，已恢复默认绑定：{error.Message}");
            }
        }

        public void ResetBindingOverrides() => _asset.RemoveAllBindingOverrides();
    }
}
