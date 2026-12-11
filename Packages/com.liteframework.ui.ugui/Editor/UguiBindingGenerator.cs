using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace LiteFramework.UI.Ugui.Editor
{
    /// <summary>按控件名前缀为可绑定视图脚本生成引用赋值。</summary>
    public static class UguiBindingGenerator
    {
        [MenuItem("LiteFramework/UI/生成 UI 绑定")]
        public static void GenerateSelected()
        {
            GameObject selected = Selection.activeGameObject;
            if (selected == null) { Debug.LogWarning("未选中 UI Prefab。"); return; }
            int count = 0;
            foreach (MonoBehaviour component in selected.GetComponents<MonoBehaviour>())
            {
                if (component == null || component.GetType().GetCustomAttribute<UiBindableAttribute>() == null) continue;
                count += BindComponent(selected, component);
            }
            if (count > 0) PrefabUtility.SavePrefabAsset(selected);
            Debug.Log("UI 绑定生成完成，赋值 " + count + " 个字段。");
        }

        internal static int BindComponent(GameObject root, MonoBehaviour target)
        {
            int count = 0;
            foreach (FieldInfo field in target.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public))
            {
                if (field.GetCustomAttribute<SerializeField>() == null || !typeof(Component).IsAssignableFrom(field.FieldType)) continue;
                string prefix = field.Name.StartsWith("_", StringComparison.Ordinal) ? field.Name.Substring(1) : field.Name;
                Transform candidate = FindByPrefix(root.transform, prefix);
                if (candidate == null) continue;
                Component value = FindComponent(candidate.gameObject, prefix, field.FieldType);
                if (value == null) continue;
                field.SetValue(target, value);
                EditorUtility.SetDirty(target);
                count++;
            }
            return count;
        }

        private static Transform FindByPrefix(Transform root, string name)
        {
            return root.GetComponentsInChildren<Transform>(true)
                .FirstOrDefault(t => t != root && string.Equals(t.name, name, StringComparison.Ordinal));
        }

        private static Component FindComponent(GameObject objectRoot, string name, Type type)
        {
            Type expected = type;
            if (name.StartsWith("Ddl_", StringComparison.Ordinal)) expected = typeof(TMP_Dropdown);
            if (name.StartsWith("Inp_", StringComparison.Ordinal)) expected = typeof(TMP_InputField);
            if (name.StartsWith("Lst_", StringComparison.Ordinal)) expected = typeof(UguiRecycledListView);
            return objectRoot.GetComponent(expected) as Component;
        }
    }
}
