using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using LiteFramework.UI.Ugui.Editor;

namespace LiteFramework.UI.Ugui.Tests
{
    /// <summary>验证 UGUI 预制件体检器的根节点规则。</summary>
    public sealed class UguiEditorRulesTests
    {
        [Test]
        public void MissingRootComponentsAreReported()
        {
            GameObject root = new GameObject("PrefabRoot");
            Assert.That(UguiPrefabValidator.CollectErrors(root), Is.EquivalentTo(new[] { "Canvas", "CanvasGroup", "GraphicRaycaster" }));
            Object.DestroyImmediate(root);
        }

        [Test]
        public void CompleteRootPassesRootComponentRules()
        {
            GameObject root = new GameObject("PrefabRoot", typeof(Canvas), typeof(CanvasGroup), typeof(GraphicRaycaster));
            Assert.That(UguiPrefabValidator.CollectErrors(root), Is.Empty);
            Object.DestroyImmediate(root);
        }
    }
}
