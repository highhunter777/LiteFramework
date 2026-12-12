using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Clock;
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

    /// <summary>指定活动特效达到预算时的处理方式。</summary>
    public enum VfxOverflowPolicy
    {
        Reject,
        RecycleOldest
    }

    /// <summary>配置特效预算、超限策略和自动回收时钟。</summary>
    public sealed class VfxServiceOptions
    {
        /// <summary>同时活动的特效上限，零表示不限。</summary>
        public int MaxActive { get; set; }
        public VfxOverflowPolicy OverflowPolicy { get; set; } = VfxOverflowPolicy.RecycleOldest;
        public GameClock Clock { get; set; }
    }

    /// <summary>描述特效资源、初始姿态、挂点、回收时长和归属。</summary>
    public readonly struct VfxPlayRequest
    {
        public VfxPlayRequest(AssetKey assetKey, Vector3 position, Quaternion rotation, Transform followTarget,
            bool followRotation, Vector3? scale, float durationOverride)
            : this(assetKey, position, rotation, followTarget, followRotation, scale, durationOverride, null) { }

        public VfxPlayRequest(AssetKey assetKey, Vector3 position, Quaternion rotation, Transform followTarget = null,
            bool followRotation = true, Vector3? scale = null, float durationOverride = 0, object owner = null)
        {
            AssetKey = assetKey;
            Position = position;
            Rotation = rotation;
            FollowTarget = followTarget;
            FollowRotation = followRotation;
            Scale = scale ?? Vector3.one;
            DurationOverride = durationOverride;
            Owner = owner;
        }
        public AssetKey AssetKey { get; }
        public Vector3 Position { get; }
        public Quaternion Rotation { get; }
        public Transform FollowTarget { get; }
        public bool FollowRotation { get; }
        public Vector3 Scale { get; }
        public float DurationOverride { get; }
        public object Owner { get; }
    }

    /// <summary>提供特效播放、停止与活动句柄查询。</summary>
    public interface IVfxService : IDisposable
    {
        ValueTask<VfxHandle> PlayAsync(VfxPlayRequest request, CancellationToken ct = default);
        bool Stop(VfxHandle handle, bool immediate = false);
        void StopAll(bool immediate = false);
        void StopAll(object owner, bool immediate = false);
        bool IsAlive(VfxHandle handle);
        int ActiveCount { get; }
    }

    /// <summary>通过预制体池播放特效并自动回收结束的实例。</summary>
    public sealed class UnityVfxService : IVfxService
    {
        /// <summary>记录活动特效及其回收所需信息。</summary>
        private sealed class Active
        {
            public VfxHandle Handle;
            public AssetKey AssetKey;
            public GameObject Instance;
            public VfxAutoRecycleAgent Agent;
            public object Owner;
            public LinkedListNode<VfxHandle> OrderNode;
        }
        private readonly AssetPrefabPool _pool;
        private readonly Dictionary<long, Active> _active = new();
        private readonly Dictionary<object, HashSet<VfxHandle>> _byOwner = new();
        private readonly LinkedList<VfxHandle> _playOrder = new();
        private readonly int _maxActive;
        private readonly VfxOverflowPolicy _overflowPolicy;
        private readonly GameClock _clock;
        private long _nextId;
        private int _generation;
        private int _rejectedCount;
        private int _autoRecycledCount;
        private bool _disposed;

        public UnityVfxService(IAssetService assets) : this(assets, null, null) { }

        public UnityVfxService(IAssetService assets, Transform poolParent = null) : this(assets, poolParent, null) { }

        public UnityVfxService(IAssetService assets, Transform poolParent, VfxServiceOptions options)
        {
            options ??= new VfxServiceOptions();
            if (options.MaxActive < 0) throw new ArgumentOutOfRangeException(nameof(options.MaxActive));
            if (!Enum.IsDefined(typeof(VfxOverflowPolicy), options.OverflowPolicy))
                throw new ArgumentOutOfRangeException(nameof(options.OverflowPolicy));
            _maxActive = options.MaxActive;
            _overflowPolicy = options.OverflowPolicy;
            _clock = options.Clock;
            _pool = new AssetPrefabPool(assets, poolParent);
        }

        public int ActiveCount { get { ThrowIfDisposed(); return _active.Count; } }

        /// <summary>累计因超出预算而拒绝的播放次数。</summary>
        public int RejectedCount { get { ThrowIfDisposed(); return _rejectedCount; } }

        /// <summary>累计因超出预算而淘汰的活动特效数。</summary>
        public int AutoRecycledCount { get { ThrowIfDisposed(); return _autoRecycledCount; } }

        public async ValueTask<VfxHandle> PlayAsync(VfxPlayRequest request, CancellationToken ct = default)
        {
            ThrowIfDisposed();
            if (!request.AssetKey.IsValid) throw new ArgumentException("特效地址不能为空。", nameof(request));
            ct.ThrowIfCancellationRequested();
            if (RejectAtCapacity()) return default;
            GameObject instance = await _pool.SpawnAsync(request.AssetKey, request.Position, request.Rotation, null, ct);
            ThrowIfDisposed();
            if (instance == null) return default;
            if (ct.IsCancellationRequested || RejectAtCapacity())
            {
                _pool.Release(request.AssetKey, instance);
                ct.ThrowIfCancellationRequested();
                return default;
            }

            while (IsAtCapacity)
            {
                _autoRecycledCount++;
                Recycle(_playOrder.First.Value);
                ThrowIfDisposed();
            }

            var handle = new VfxHandle(++_nextId, ++_generation);
            instance.transform.localScale = request.Scale;
            VfxAutoRecycleAgent agent = instance.GetComponent<VfxAutoRecycleAgent>() ?? instance.AddComponent<VfxAutoRecycleAgent>();
            var active = new Active
            {
                Handle = handle, AssetKey = request.AssetKey, Instance = instance, Agent = agent,
                Owner = request.Owner, OrderNode = _playOrder.AddLast(handle)
            };
            _active.Add(handle.Id, active);
            if (request.Owner != null)
            {
                if (!_byOwner.TryGetValue(request.Owner, out var handles))
                    _byOwner.Add(request.Owner, handles = new HashSet<VfxHandle>());
                handles.Add(handle);
            }
            agent.Begin(request.FollowTarget, request.FollowRotation, request.DurationOverride, _clock, () => Recycle(handle));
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
            foreach (VfxHandle handle in new List<VfxHandle>(_playOrder)) Stop(handle, immediate);
        }

        /// <summary>停止与指定归属匹配的活动特效。</summary>
        public void StopAll(object owner, bool immediate = false)
        {
            ThrowIfDisposed();
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            if (!_byOwner.TryGetValue(owner, out var handles)) return;
            foreach (VfxHandle handle in new List<VfxHandle>(handles)) Stop(handle, immediate);
        }
        public bool IsAlive(VfxHandle handle) { ThrowIfDisposed(); return TryGet(handle, out _); }
        public void Dispose() { if (_disposed) return; StopAll(true); _disposed = true; _pool.Dispose(); }

        private bool IsAtCapacity => _maxActive > 0 && _active.Count >= _maxActive;

        private bool RejectAtCapacity()
        {
            if (_overflowPolicy != VfxOverflowPolicy.Reject || !IsAtCapacity) return false;
            _rejectedCount++;
            return true;
        }

        private bool Recycle(VfxHandle handle)
        {
            if (!TryGet(handle, out Active active)) return false;
            _active.Remove(handle.Id);
            _playOrder.Remove(active.OrderNode);
            if (active.Owner != null)
            {
                var handles = _byOwner[active.Owner];
                handles.Remove(handle);
                if (handles.Count == 0) _byOwner.Remove(active.Owner);
            }
            if (active.Agent == null) return _pool.Release(active.AssetKey, active.Instance);
            active.Agent.ClearParticles();
            active.Agent.End();
            return _pool.Release(active.AssetKey, active.Instance);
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
        private double _deadline;
        private GameClock _clock;
        private bool _hasDeadline;
        private bool _stopped;
        private Action _recycle;
        private ParticleSystem[] _systems;
        internal void Begin(Transform target, bool followRotation, float duration, GameClock clock, Action recycle)
        {
            _target = target; _followRotation = followRotation; _recycle = recycle;
            if (target != null)
            {
                _localPosition = target.InverseTransformPoint(transform.position);
                _relativeRotation = Quaternion.Inverse(target.rotation) * transform.rotation;
            }
            _systems = GetComponentsInChildren<ParticleSystem>(true);
            _clock = clock;
            _hasDeadline = duration > 0;
            _deadline = Now + duration;
            _stopped = false;
        }

        private double Now => _clock?.TotalSeconds ?? Time.unscaledTime;

        private void Update()
        {
            if (_target != null)
            {
                transform.position = _target.TransformPoint(_localPosition);
                if (_followRotation) transform.rotation = _target.rotation * _relativeRotation;
            }
            if (_hasDeadline && Now >= _deadline) { _recycle?.Invoke(); return; }
            if (_systems == null || (_systems.Length == 0 && !_stopped)) return;
            for (int i = 0; i < _systems.Length; i++) if (_systems[i] != null && _systems[i].IsAlive(true)) return;
            _recycle?.Invoke();
        }
        internal void ClearParticles()
        { if (_systems == null) _systems = GetComponentsInChildren<ParticleSystem>(true); foreach (ParticleSystem system in _systems) if (system != null) system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); }
        internal void StopEmission()
        {
            _stopped = true;
            foreach (ParticleSystem system in _systems)
                if (system != null) system.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }
        internal void End() { _recycle = null; _target = null; _systems = null; _clock = null; _hasDeadline = false; }
    }
}
