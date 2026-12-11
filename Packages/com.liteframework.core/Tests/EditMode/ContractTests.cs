using System;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Vfs;
using NUnit.Framework;

namespace LiteFramework.Core.Tests
{
    /// <summary>
    /// 验证资源租约的释放行为和相对路径的校验规则。
    /// </summary>
    public sealed class ContractTests
    {
        [Test]
        public void SafeRelativePathRejectsTraversalAndRoots()
        {
            Assert.Throws<ArgumentException>(() => new SafeRelativePath("../outside"));
            Assert.Throws<ArgumentException>(() => new SafeRelativePath("C:/outside"));
            Assert.That(new SafeRelativePath("settings/user.json").Value, Is.EqualTo("settings/user.json"));
        }

        [Test]
        public void AssetLeaseReleasesOnce()
        {
            int released = 0;
            var lease = new AssetLease<object>(new object(), () => released++);
            Assert.That(lease.IsDisposed, Is.False);
            Assert.That(lease.Asset, Is.Not.Null);
            lease.Dispose();
            Assert.That(lease.IsDisposed, Is.True);
            lease.Dispose();
            Assert.That(released, Is.EqualTo(1));
            Assert.Throws<ObjectDisposedException>(() => _ = lease.Asset);
        }
    }
}
