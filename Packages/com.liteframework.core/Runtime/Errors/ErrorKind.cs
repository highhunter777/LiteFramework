namespace LiteFramework.Core.Errors
{
    /// <summary>
    /// 对错误的性质进行分类。
    /// </summary>
    public enum ErrorKind
    {
        Unknown,
        InvalidArgument,
        NotFound,
        AlreadyExists,
        PermissionDenied,
        Timeout,
        Unavailable,
        Cancelled,
        Internal
    }
}
