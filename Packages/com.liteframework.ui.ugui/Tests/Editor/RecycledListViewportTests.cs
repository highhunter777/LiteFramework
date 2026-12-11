using NUnit.Framework;

namespace LiteFramework.UI.Ugui.Tests
{
    /// <summary>验证循环列表的可见区间和槽位坐标计算。</summary>
    public sealed class RecycledListViewportTests
    {
        [Test]
        public void VerticalGridCalculatesRangeAndCoordinates()
        {
            var viewport = new RecycledListViewport(true, 2, 1, 100f, 50f, 10f, 5f, 1);
            Assert.That(viewport.GetFirstVisible(20, 60f), Is.EqualTo(0));
            Assert.That(viewport.GetLastVisible(20, 220f, 120f, 60f), Is.GreaterThanOrEqualTo(5));
            RecycledListSlot slot = viewport.GetSlot(0, 3);
            Assert.That(slot.X, Is.EqualTo(110f));
            Assert.That(slot.Y, Is.EqualTo(-55f));
        }

        [Test]
        public void HorizontalListCalculatesContentLength()
        {
            var viewport = new RecycledListViewport(false, 1, 1, 80f, 40f, 8f, 0f, 0);
            Assert.That(viewport.GetContentLength(5), Is.EqualTo(432f));
            Assert.That(viewport.GetSlot(0, 2).X, Is.EqualTo(176f));
        }
    }
}

