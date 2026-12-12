using System;
using System.Collections.Generic;
using System.IO;
using global::YooAsset.Editor;
using LiteFramework.Editor;
using UnityEditor;
using UnityEngine;

namespace LiteFramework.Asset.YooAsset.Editor
{
    /// <summary>从 YooAsset 收集器配置生成主资源的加载键。</summary>
    public static class YooAssetKeyGenerator
    {
        /// <summary>生成项目的 YooAsset 资源键文件。</summary>
        [MenuItem("LiteFramework/Assets/Generate AssetKeys (YooAsset)")]
        public static void Generate()
        {
            string[] settings = AssetDatabase.FindAssets($"t:{nameof(BundleCollectorSetting)}");
            if (settings.Length != 1)
            {
                Debug.LogWarning(settings.Length == 0
                    ? "未找到 YooAsset 收集器配置，请先在 YooAsset 中配置资源收集器。"
                    : "找到多份 YooAsset 收集器配置，请保留一份后重新生成资源键。");
                return;
            }

            string settingPath = AssetDatabase.GUIDToAssetPath(settings[0]);
            var setting = AssetDatabase.LoadAssetAtPath<BundleCollectorSetting>(settingPath);
            if (setting == null)
            {
                Debug.LogWarning($"无法加载 YooAsset 收集器配置：{settingPath}");
                return;
            }

            var entries = new List<AssetKeyEntry>();
            try
            {
                CollectEntries(setting, entries);
            }
            catch (Exception exception) when (exception is InvalidOperationException || exception is ArgumentException)
            {
                Debug.LogWarning($"无法从 YooAsset 收集器配置生成资源键：{exception.Message}");
                return;
            }

            var options = new AssetKeyGeneratorOptions();
            if (!AssetKeyCodeGenerator.WriteIfChanged(entries, options))
            {
                Debug.Log($"YooAsset 资源键没有变化：{options.OutputPath}");
                return;
            }

            Debug.Log($"已生成 YooAsset 资源键：{options.OutputPath}");
            AssetDatabase.Refresh();
        }

        private static void CollectEntries(BundleCollectorSetting setting, List<AssetKeyEntry> entries)
        {
            foreach (var package in setting.Packages)
            {
                package.CheckConfigError();
                var command = new CollectCommand(package.PackageName,
                    BundleCollectorSettingData.GetAssetIgnoreRuleInstance(package.IgnoreRuleName))
                {
                    UniqueBundleName = setting.UniqueBundleName,
                    EnableAddressable = package.EnableAddressable,
                    AutoCollectShaders = package.AutoCollectShaders
                };
                command.SetSimulateBuild(true);

                foreach (var group in package.Groups)
                {
                    string groupName = package.PackageName + "/" + group.GroupName;
                    foreach (var asset in group.GetAllCollectAssets(command))
                    {
                        string assetPath = asset.AssetInfo.AssetPath;
                        string address = string.IsNullOrWhiteSpace(asset.Address) ? assetPath : asset.Address;
                        entries.Add(new AssetKeyEntry(groupName, Path.GetFileNameWithoutExtension(assetPath), address));
                    }
                }
            }
        }
    }
}
