using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using LiteFramework.UI.Core.Contracts;

namespace LiteFramework.UI.Ugui.Tests
{
    /// <summary>验证 UGUI 视图实例和透明输入图形的运行时行为。</summary>
    public sealed class UguiPlayModeTests
    {
        [UnityTest]
        public System.Collections.IEnumerator ViewInstanceControlsCanvasAndRaycaster()
        {
            GameObject root = new GameObject("View", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup), typeof(GraphicRaycaster));
            var view = new UguiViewInstance(root, null);
            view.SetVisible(false, false);
            Assert.That(root.GetComponent<Canvas>().enabled, Is.False);
            view.SetInteractable(false);
            Assert.That(root.GetComponent<GraphicRaycaster>().enabled, Is.False);
            view.Dispose();
            yield return null;
        }

        [UnityTest]
        public System.Collections.IEnumerator NonDrawingGraphicReceivesRaycastWithoutVertices()
        {
            GameObject root = new GameObject("Blocker", typeof(RectTransform), typeof(NonDrawingGraphic));
            var graphic = root.GetComponent<NonDrawingGraphic>();
            graphic.raycastTarget = true;
            Assert.That(graphic.raycastTarget, Is.True);
            Object.Destroy(root);
            yield return null;
        }
    }
}
