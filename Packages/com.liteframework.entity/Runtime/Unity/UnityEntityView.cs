using LiteFramework.Entity.Core;
using LiteFramework.Entity.Core.Contracts;
using UnityEngine;

namespace LiteFramework.Entity.Unity
{
    /// <summary>保存当前实体句柄的 Unity 表现组件基类。</summary>
    public class UnityEntityView : MonoBehaviour, IEntityView
    {
        public EntityHandle Handle { get; private set; }

        public virtual void OnBind(EntityHandle handle, object context) => Handle = handle;
        public virtual void OnUnbind() => Handle = default;
    }
}
