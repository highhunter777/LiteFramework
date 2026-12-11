// Responsibility: Verifies cross-capability contracts and safe virtual paths.
using System;
using LiteFramework.Contracts.Asset;
using LiteFramework.Contracts.Vfs;
using NUnit.Framework;

namespace LiteFramework.Contracts.Tests
{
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
