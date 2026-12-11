using UnityEditor;
using UnityEngine;
using LiteFramework.Editor.Validation;

namespace LiteFramework.Editor
{
    /// <summary>
    /// 注册并执行 Unity 编辑器的包架构校验命令。
    /// </summary>
    public static class PackageValidationMenu
    {
        [MenuItem("LiteFramework/Architecture/Validate Packages")]
        public static void ValidatePackages()
        {
            ValidationReport report = PackageArchitectureValidator.Validate(
                System.IO.Path.Combine(DirectoryRoot(), "Packages"),
                System.IO.Path.Combine(DirectoryRoot(), "Assets"));
            string summary = report.BuildSummary("LiteFramework package validation");
            if (report.Success)
            {
                Debug.Log(summary);
            }
            else
            {
                Debug.LogError(summary);
            }
        }

        private static string DirectoryRoot()
        {
            return System.IO.Directory.GetParent(Application.dataPath).FullName;
        }
    }
}
