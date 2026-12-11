using System;
using UnityEngine;

namespace LiteFramework.HotUpdate.HybridClr.Editor
{
    /// <summary>指定热更清单、AOT 元数据和热更程序集的项目内导出位置。</summary>
    [CreateAssetMenu(menuName = "LiteFramework/Hot Update Build Config")]
    public sealed class HotUpdateBuildConfig : ScriptableObject
    {
        public string ManifestFileName = HotUpdateManifest.DefaultFileName;
        public string ManifestOutputDirectory;
        public string AotOutputDirectory;
        public string HotUpdateOutputDirectory;
        public string[] AdditionalAotAssemblies = Array.Empty<string>();
    }
}
