namespace LiteFramework.Entity.Unity
{
    /// <summary>接收实例从对象池借出和归还时的通知。</summary>
    public interface IPoolable
    {
        void OnSpawn();
        void OnDespawn();
    }
}
