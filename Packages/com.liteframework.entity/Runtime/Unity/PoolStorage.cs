using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Pool;
using Object = UnityEngine.Object;

namespace LiteFramework.Entity.Unity
{
    /// <summary>复用单种预制体的实例及其池生命周期。</summary>
    internal sealed class PoolStorage<T> where T : Object
    {
        private readonly T _prefab;
        private readonly Transform _root;
        private readonly Func<T, GameObject> _getObject;
        private readonly List<T> _idle = new();
        private readonly HashSet<T> _active = new();
        private bool _retired;

        public PoolStorage(T prefab, Transform root, Func<T, GameObject> getObject)
        {
            _prefab = prefab;
            _root = root;
            _getObject = getObject;
        }

        public bool HasActive
        {
            get
            {
                _active.RemoveWhere(instance => instance == null);
                return _active.Count != 0;
            }
        }

        public static Transform CreateRoot(string name, Transform parent)
        {
            var root = new GameObject(name);
            root.SetActive(false);
            root.transform.SetParent(parent, false);
            return root.transform;
        }

        public static void Destroy(GameObject instance)
        {
            if (instance == null) return;
            if (Application.isPlaying) Object.Destroy(instance);
            else Object.DestroyImmediate(instance);
        }

        public void Prewarm(int count, int maxIdle)
        {
            int target = Math.Min(count, maxIdle);
            _idle.RemoveAll(instance => instance == null);
            while (_idle.Count < target) _idle.Add(Create());
        }

        public T Spawn(Transform parent, Vector3 position, Quaternion rotation)
        {
            T instance = null;
            while (_idle.Count > 0 && instance == null)
            {
                int last = _idle.Count - 1;
                instance = _idle[last];
                _idle.RemoveAt(last);
            }
            if (instance == null) instance = Create();
            _active.Add(instance);

            GameObject gameObject = _getObject(instance);
            try
            {
                Transform transform = gameObject.transform;
                transform.SetParent(parent, false);
                transform.SetPositionAndRotation(position, rotation);
                gameObject.SetActive(true);
                Notify(gameObject, spawning: true);
                if (_retired || instance == null || !_active.Contains(instance))
                    throw new InvalidOperationException("实例在借出回调期间已失效。");
                return instance;
            }
            catch
            {
                _active.Remove(instance);
                Destroy(gameObject);
                throw;
            }
        }

        public bool Release(T instance, int maxIdle)
        {
            if (ReferenceEquals(instance, null) || !_active.Remove(instance) || instance == null) return false;
            GameObject gameObject = _getObject(instance);
            try
            {
                Notify(gameObject, spawning: false);
                if (instance == null) return true;

                gameObject.SetActive(false);
                if (!_retired && _root != null && _idle.Count < maxIdle)
                {
                    gameObject.transform.SetParent(_root, false);
                    _idle.Add(instance);
                    return true;
                }
            }
            catch
            {
                Destroy(gameObject);
                throw;
            }
            Destroy(gameObject);
            return true;
        }

        public void ClearIdle()
        {
            foreach (T instance in _idle)
                if (instance != null) Destroy(_getObject(instance));
            _idle.Clear();
        }

        public void Clear()
        {
            _retired = true;
            try
            {
                while (_active.Count > 0)
                {
                    var iterator = _active.GetEnumerator();
                    iterator.MoveNext();
                    T instance = iterator.Current;
                    try { Release(instance, 0); }
                    catch (Exception error) { Debug.LogException(error); }
                }
            }
            finally { ClearIdle(); }
        }

        private T Create()
        {
            T instance = Object.Instantiate(_prefab, _root, false);
            _getObject(instance).SetActive(false);
            return instance;
        }

        private static void Notify(GameObject instance, bool spawning)
        {
            if (instance == null) return;
            using (ListPool<MonoBehaviour>.Get(out List<MonoBehaviour> behaviours))
            {
                instance.GetComponentsInChildren(true, behaviours);
                foreach (MonoBehaviour behaviour in behaviours)
                {
                    if (behaviour == null || !(behaviour is IPoolable poolable)) continue;
                    if (spawning) poolable.OnSpawn();
                    else poolable.OnDespawn();
                }
            }
        }
    }
}
