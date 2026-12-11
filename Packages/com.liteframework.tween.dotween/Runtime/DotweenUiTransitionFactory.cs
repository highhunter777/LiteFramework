using System;
using LiteFramework.UI.Core.Contracts;
using UnityEngine;

namespace LiteFramework.Tween.Dotween
{
    /// <summary>复用根节点的转场组件，或为窗口挂载默认 DOTween 转场。</summary>
    public static class DotweenUiTransitionFactory
    {
        public static IUiTransition Create(GameObject root)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            return root.GetComponent<IUiTransition>() ?? root.AddComponent<DotweenUiTransition>();
        }
    }
}
