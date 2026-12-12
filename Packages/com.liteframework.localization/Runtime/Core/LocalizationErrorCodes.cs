using LiteFramework.Core.Errors;

namespace LiteFramework.Localization.Core
{
    /// <summary>定义词表加载与词条查询的诊断码。</summary>
    public static class LocalizationErrorCodes
    {
        public static readonly ErrorCode SourceLoadFailed = new("localization.source-load-failed");
        public static readonly ErrorCode KeyMissing = new("localization.key-missing");
    }
}
