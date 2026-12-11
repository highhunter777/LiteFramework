using UnityEngine;
using UnityEngine.UI;

namespace LiteFramework.UI.Ugui
{
    /// <summary>接收射线但不生成绘制顶点的图形组件。</summary>
    public sealed class NonDrawingGraphic : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper vertexHelper) => vertexHelper.Clear();

        protected override void UpdateMaterial() { }
    }
}
