using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace LiteFramework.UI.Ugui.Editor
{
    /// <summary>检查选中 UI 预制件的组件、层级和性能风险。</summary>
    public static class UguiPrefabValidator
    {
        [MenuItem("LiteFramework/UI/检查选中 UI Prefab")]
        public static void ValidateSelected()
        {
            GameObject selected = Selection.activeGameObject;
            if (selected == null) { Debug.LogWarning("未选中 UI Prefab。"); return; }
            List<string> errors = new List<string>();
            List<string> warnings = new List<string>();
            Canvas canvas = selected.GetComponent<Canvas>();
            if (canvas == null) errors.Add("根节点缺少 Canvas。");
            if (selected.GetComponent<CanvasGroup>() == null) errors.Add("根节点缺少 CanvasGroup。");
            if (selected.GetComponent<GraphicRaycaster>() == null) errors.Add("根节点缺少 GraphicRaycaster。");

            foreach (Component component in selected.GetComponentsInChildren<Component>(true))
            {
                if (component == null) { errors.Add("存在 Missing Script。"); continue; }
                if (component.transform is RectTransform rect && rect.anchoredPosition3D.z != 0f)
                    warnings.Add(rect.name + " 的 Z 值不是 0。");
                if (component is Image image && image.raycastTarget && image.color.a <= 0f)
                    warnings.Add(image.name + " 是透明且无图 Image，却接收射线。");
                if (component is Mask)
                    warnings.Add(component.name + " 使用 Stencil Mask，建议使用 RectMask2D。");
                if (component is Animator && component.transform is RectTransform)
                    warnings.Add(component.name + " 在 RectTransform 上挂载 Animator。");
            }

            if (errors.Count == 0 && warnings.Count == 0) Debug.Log("UI Prefab 检查通过。");
            else
            {
                foreach (string error in errors) Debug.LogError(error, selected);
                foreach (string warning in warnings) Debug.LogWarning(warning, selected);
            }
        }

        /// <summary>收集选中 UI 根节点缺失的必要组件名称。</summary>
        public static string[] CollectErrors(GameObject root)
        {
            var result = new List<string>();
            if (root.GetComponent<Canvas>() == null) result.Add("Canvas");
            if (root.GetComponent<CanvasGroup>() == null) result.Add("CanvasGroup");
            if (root.GetComponent<GraphicRaycaster>() == null) result.Add("GraphicRaycaster");
            return result.ToArray();
        }
    }
}
