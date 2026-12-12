using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace LiteFramework.Editor
{
    /// <summary>扫描项目的 Resources 并生成资源键。</summary>
    public static class ResourcesAssetKeyGenerator
    {
        /// <summary>生成项目的 Resources 资源键文件。</summary>
        [MenuItem("LiteFramework/Assets/Generate AssetKeys (Resources)")]
        public static void Generate()
        {
            var options = new AssetKeyGeneratorOptions();
            if (!AssetKeyCodeGenerator.WriteIfChanged(CollectEntries(), options))
            {
                Debug.Log($"Resources 资源键没有变化：{options.OutputPath}");
                return;
            }

            Debug.Log($"已生成 Resources 资源键：{options.OutputPath}");
            AssetDatabase.Refresh();
        }

        private static IEnumerable<AssetKeyEntry> CollectEntries()
        {
            const string resourcesSegment = "/Resources/";
            foreach (string assetPath in AssetDatabase.GetAllAssetPaths())
            {
                if (!assetPath.StartsWith("Assets/", StringComparison.Ordinal) ||
                    assetPath.IndexOf("/Editor/", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;

                int resourcesIndex = assetPath.LastIndexOf(resourcesSegment, StringComparison.OrdinalIgnoreCase);
                if (resourcesIndex < 0 || AssetDatabase.IsValidFolder(assetPath)) continue;

                string extension = Path.GetExtension(assetPath);
                if (string.Equals(extension, ".cs", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(extension, ".meta", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(extension, ".unity", StringComparison.OrdinalIgnoreCase))
                    continue;

                string relativePath = assetPath.Substring(resourcesIndex + resourcesSegment.Length);
                string address = Path.ChangeExtension(relativePath, null);
                int separator = address.IndexOf('/');
                string group = separator >= 0 ? address.Substring(0, separator) : "Root";
                string name = address.Substring(address.LastIndexOf('/') + 1);
                if (string.IsNullOrWhiteSpace(name))
                {
                    Debug.LogWarning($"无法为 Resources 资源生成有效的键：{assetPath}");
                    continue;
                }

                yield return new AssetKeyEntry(group, name, address);
            }
        }
    }
}
