using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Entity.Unity;
using UnityEngine;

namespace LiteFramework.Vfx.Unity
{
    /// <summary>标识一次特效播放及其实例代次。</summary>
    public readonly struct VfxHandle : IEquatable<VfxHandle>
    {
        public VfxHandle(long id, int generation) { Id = id; Generation = generation; }
        public long Id { get; }
        public int Generation { get; }
        public bool Equals(VfxHandle other) => Id == other.Id && Generation == other.Generation;
        public override bool Equals(object obj) => obj is VfxHandle other && Equals(other);
        public override int GetHashCode() => unchecked((Id.GetHashCode() * 397) ^ Generation);
    }

    /// <summary>描述特效资源、初始姿态、挂点和自动回收时长。</summary>
    public readonly struct VfxPlayRequest
    {
        public VfxPlayRequest(string address, Vector3 position, Quaternion rotation, Transform followTarget = null,
            bool followRotation = true, Vector3? scale = null, float durationOverride = 0)
        { Address = address; Position = position; Rotation = rotation; FollowTarget = followTarget; FollowRotation = followRotation; Scale = scale ?? Vector3.one; DurationOverride = durationOverride; }
        public string Address { get; }
        public Vector3 Position { get; }
        public Quaternion Rotation { get; }
        public Transform FollowTarget { get; }
        public bool FollowRotation { get; }
        public Vector3 Scale { get; }
        public float DurationOverride { get; }
    }

    /// <summary>提供特效播放、停止与活动句柄查询。</summary>
    public interface IVfxService : IDisposable
    {
        ValueTask<VfxHandle> PlayAsync(VfxPlayRequest request, CancellationToken ct = default);
        bool Stop(VfxHandle handle, bool immediate = false);
        void StopAll(bool immediate = false);
        bool IsAlive(VfxHandle handle);
        int ActiveCount { get; }
    }

    /// <summary>通过预制体池播放特效并自动回收结束的实例。</summary>
    public sealed class UnityVfxService : IVfxService
    {
        private sealed class Active
        {
            public VfxHandle Handle;
            public string Address;
            public GameObject Instance;
            public VfxAutoRecycleAgent Agent;
        }
        private readonly AssetPrefabPool _pool;
        private readonly Dictionary<long, Active> _active = new();
        private long _nextId;
        private int _generation;
        private bool _disposed;
        public UnityVfxService(IAssetService assets, Transform poolParent = null) => _pool = new AssetPrefabPool(assets, poolParent);
        public int ActiveCount { get { ThrowIfDisposed(); return _active.Count; } }
        public async ValueTask<VfxHandle> PlayAsync(VfxPlayRequest request, CancellationToken ct = default)
        {
            ThrowIfDisposed();
            if (string.IsNullOrWhiteSpace(request.Address)) throw new ArgumentException("特效地址不能为空。", nameof(request));
            GameObject instance = await _pool.SpawnAsync(request.Address, request.Position, request.Rotation, null, ct);
            if (instance == null) return default;
            var handle = new VfxHandle(++_nextId, ++_generation);
            instance.transform.localScale = request.Scale;
            VfxAutoRecycleAgent agent = instance.GetComponent<VfxAutoRecycleAgent>() ?? instance.AddComponent<VfxAutoRecycleAgent>();
            var active = new Active { Handle = handle, Address = request.Address, Instance = instance, Agent = agent };
            _active.Add(handle.Id, active);
            agent.Begin(request.FollowTarget, request.FollowRotation, request.DurationOverride, () => Recycle(handle));
            foreach (ParticleSystem system in instance.GetComponentsInChildren<ParticleSystem>(true)) system.Play(true);
            return handle;
        }
        public bool Stop(VfxHandle handle, bool immediate = false)
        {
            ThrowIfDisposed();
            if (!TryGet(handle, out Active active)) return false;
            if (immediate) return Recycle(handle);
            active.Agent.StopEmission();
            return true;
        }
        public void StopAll(bool immediate = false)
        {
            ThrowIfDisposed();
            var handles = new List<VfxHandle>();
            foreach (Active active in _active.Values) handles.Add(active.Handle);
            foreach (VfxHandle handle in handles) Stop(handle, immediate);
        }
        public bool IsAlive(VfxHandle handle) { ThrowIfDisposed(); return TryGet(handle, out _); }
        public void Dispose() { if (_disposed) return; StopAll(true); _disposed = true; _pool.Dispose(); }
        private bool Recycle(VfxHandle handle)
        {
            if (!TryGet(handle, out Active active)) return false;
            _active.Remove(handle.Id);
            active.Agent.ClearParticles();
            active.Agent.End();
            return _pool.Release(active.Address, active.Instance);
        }
        private bool TryGet(VfxHandle handle, out Active active) =>
            _active.TryGetValue(handle.Id, out active) && active.Handle.Generation == handle.Generation;
        private void ThrowIfDisposed() { if (_disposed) throw new ObjectDisposedException(nameof(UnityVfxService)); }
    }

    /// <summary>监测特效粒子与时限并通知服务回收实例。</summary>
    public sealed class VfxAutoRecycleAgent : MonoBehaviour
    {
        private Transform _target;
        private bool _followRotation;
        private Vector3 _localPosition;
        private Quaternion _relativeRotation;
        private float _deadline;
        private bool _hasDeadline;
        private Action _recycle;
        private ParticleSystem[] _systems;
        internal void Begin(Transform target, bool followRotation, float duration, Action recycle)
        {
            _target = target; _followRotation = followRotation; _recycle = recycle;
            if (target != null)
            {
                _localPosition = target.InverseTransformPoint(transform.position);
                _relativeRotation = Quaternion.Inverse(target.rotation) * transform.rotation;
            }
            _systems = GetComponentsInChildren<ParticleSystem>(true);
            _hasDeadline = duration > 0; _deadline = Time.unscaledTime + duration;
        }
        private void Update()
        {
            if (_target != null)
            {
                transform.position = _target.TransformPoint(_localPosition);
                if (_followRotation) transform.rotation = _target.rotation * _relativeRotation;
            }
            if (_hasDeadline && Time.unscaledTime >= _deadline) { _recycle?.Invoke(); return; }
            if (_systems == null || _systems.Length == 0) return;
            for (int i = 0; i < _systems.Length; i++) if (_systems[i] != null && _systems[i].IsAlive(true)) return;
            _recycle?.Invoke();
        }
        internal void ClearParticles()
        { if (_systems == null) _systems = GetComponentsInChildren<ParticleSystem>(true); foreach (ParticleSystem system in _systems) if (system != null) system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); }
        internal void StopEmission()
        { if (_systems == null) _systems = GetComponentsInChildren<ParticleSystem>(true); foreach (ParticleSystem system in _systems) if (system != null) system.Stop(true, ParticleSystemStopBehavior.StopEmitting); }
        internal void End() { _recycle = null; _target = null; _systems = null; }
    }
}
