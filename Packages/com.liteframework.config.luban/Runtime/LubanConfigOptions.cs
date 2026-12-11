using System;
using System.Collections.Generic;
using LiteFramework.Core.Vfs;

namespace LiteFramework.Config.Luban
{
    /// <summary>声明参与加载与摘要计算的表，以及是否并行读取表文件。</summary>
    public sealed class LubanConfigOptions
    {
        public IReadOnlyList<string> TableNames { get; set; }
        public bool LoadConcurrently { get; set; } = true;

        internal static void ValidateTableName(string tableName)
        {
            var path = new SafeRelativePath(tableName);
            if (path.Value.IndexOf('/') >= 0)
                throw new ArgumentException("表名必须是单个文件名。", nameof(tableName));
        }
    }
}
