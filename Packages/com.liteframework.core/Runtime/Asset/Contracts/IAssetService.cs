using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Errors;

namespace LiteFramework.Core.Asset
{
    /// <summary>
    /// 定义资源加载失败时使用的错误码。
    /// </summary>
    public static class AssetErrorCodes
    {
        public static readonly ErrorCode NotFound = new ErrorCode("asset.not-found");
    }

    /// <summary>
    /// 按资源键加载指定类型的资源并返回租约。
    /// </summary>
    public interface IAssetService
    {
        ValueTask<AssetLease<T>> LoadAsync<T>(AssetKey key, CancellationToken ct = default) where T : class;
        ValueTask<(bool Found, AssetLease<T> Lease)> TryLoadAsync<T>(AssetKey key, CancellationToken ct = default) where T : class;
        void ReleaseAll();
    }
}
