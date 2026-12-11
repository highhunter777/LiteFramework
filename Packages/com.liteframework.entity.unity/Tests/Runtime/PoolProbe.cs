using UnityEngine;

namespace LiteFramework.Entity.Unity.PlayModeTests
{
    /// <summary>记录对象借出和归还时的激活状态及位姿。</summary>
    public sealed class PoolProbe : MonoBehaviour, IPoolable
    {
        public int Spawns { get; private set; }
        public int Despawns { get; private set; }
        public Vector3 PositionOnEnable { get; private set; }
        public Transform ParentOnEnable { get; private set; }
        public bool ActiveOnDespawn { get; private set; }

        private void OnEnable()
        {
            PositionOnEnable = transform.position;
            ParentOnEnable = transform.parent;
        }

        public void OnSpawn() => Spawns++;
        public void OnDespawn()
        {
            Despawns++;
            ActiveOnDespawn = gameObject.activeInHierarchy;
        }
    }
}
