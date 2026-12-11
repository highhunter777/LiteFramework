using System.IO;
using LiteFramework.Core.Vfs;
using UnityEngine;

namespace LiteFramework.Unity.Vfs
{
    /// <summary>
    /// 提供 Unity 应用的持久化根目录。
    /// </summary>
    public sealed class UnityPathProvider : IPathProvider
    {
        public UnityPathProvider(string subdirectory = null)
        {
            string root = Application.persistentDataPath;
            if (!string.IsNullOrWhiteSpace(subdirectory))
                root = Path.Combine(root, new SafeRelativePath(subdirectory).Value.Replace('/', Path.DirectorySeparatorChar));
            RootPath = Path.GetFullPath(root);
        }

        public string RootPath { get; }
    }
}
