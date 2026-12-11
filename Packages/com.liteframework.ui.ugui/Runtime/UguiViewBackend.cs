using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.UI.Core.Contracts;
using UnityEngine;
using UnityEngine.UI;

namespace LiteFramework.UI.Ugui
{
    /// <summary>加载窗口预制件并维护各 UI 层级容器。</summary>
    public sealed class UguiViewBackend : IUiViewBackend, IDisposable
    {
        private readonly IAssetService _assets;
        private readonly Transform _root;
        private readonly Dictionary<UiLayer, RectTransform> _layers = new Dictionary<UiLayer, RectTransform>();
        private readonly NonDrawingGraphic _inputBlocker;
        private readonly Func<GameObject, IUiTransition> _defaultTransitionFactory;
        private readonly IUiFeedbackSink _feedbackSink;
        private bool _disposed;

        public UguiViewBackend(IAssetService assets, Canvas rootCanvas,
            Func<GameObject, IUiTransition> defaultTransitionFactory = null, IUiFeedbackSink feedbackSink = null)
        {
            _assets = assets ?? throw new ArgumentNullException(nameof(assets));
            if (rootCanvas == null) throw new ArgumentNullException(nameof(rootCanvas));
            _root = rootCanvas.transform;
            _defaultTransitionFactory = defaultTransitionFactory;
            _feedbackSink = feedbackSink;
            foreach (UiLayer layer in Enum.GetValues(typeof(UiLayer)))
            {
                var container = new GameObject(layer.ToString(), typeof(RectTransform));
                container.transform.SetParent(_root, false);
                var rect = (RectTransform)container.transform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = Vector2.zero;
                rect.offsetMax = Vector2.zero;
                _layers.Add(layer, rect);
            }

            var blockerObject = new GameObject("InputBlocker", typeof(RectTransform), typeof(NonDrawingGraphic));
            blockerObject.transform.SetParent(_root, false);
            var blockerRect = (RectTransform)blockerObject.transform;
            blockerRect.anchorMin = Vector2.zero;
            blockerRect.anchorMax = Vector2.one;
            blockerRect.offsetMin = Vector2.zero;
            blockerRect.offsetMax = Vector2.zero;
            blockerObject.transform.SetAsLastSibling();
            _inputBlocker = blockerObject.GetComponent<NonDrawingGraphic>();
            _inputBlocker.raycastTarget = false;
        }

        public async ValueTask<IUiViewInstance> CreateViewAsync(UiWindowDescriptor descriptor, CancellationToken ct)
        {
            ThrowIfDisposed();
            if (descriptor == null) throw new ArgumentNullException(nameof(descriptor));
            AssetLease<GameObject> lease = await _assets.LoadAsync<GameObject>(descriptor.AssetAddress, ct);
            GameObject instance = null;
            try
            {
                instance = UnityEngine.Object.Instantiate(lease.Asset, _layers[descriptor.Layer], false);
                if (_feedbackSink != null)
                    foreach (UguiClickCue cue in instance.GetComponentsInChildren<UguiClickCue>(true))
                        cue.Initialize(_feedbackSink);
                var view = new UguiViewInstance(instance, lease, _defaultTransitionFactory);
                lease = null;
                return view;
            }
            finally
            {
                if (lease != null)
                {
                    if (instance != null) UnityEngine.Object.Destroy(instance);
                    lease.Dispose();
                }
            }
        }

        public void DestroyView(IUiViewInstance view)
        {
            ThrowIfDisposed();
            if (view is not UguiViewInstance uguiView) throw new ArgumentException("视图由其他后端创建。", nameof(view));
            uguiView.Dispose();
        }

        public void SetGlobalInputBlocked(bool blocked)
        {
            ThrowIfDisposed();
            _inputBlocker.raycastTarget = blocked;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            UnityEngine.Object.Destroy(_inputBlocker.gameObject);
            foreach (RectTransform layer in _layers.Values) UnityEngine.Object.Destroy(layer.gameObject);
            _layers.Clear();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UguiViewBackend));
        }
    }

    /// <summary>控制窗口根节点、画布交互组件和转场动画。</summary>
    public sealed class UguiViewInstance : IUiViewInstance, IDisposable
    {
        private readonly GameObject _root;
        private readonly Canvas _canvas;
        private readonly CanvasGroup _group;
        private readonly GraphicRaycaster _raycaster;
        private readonly IUiTransition _transition;
        private IDisposable _lease;
        private bool _disposed;

        public UguiViewInstance(GameObject root, IDisposable lease,
            Func<GameObject, IUiTransition> defaultTransitionFactory = null)
        {
            _root = root != null ? root : throw new ArgumentNullException(nameof(root));
            _lease = lease;
            _canvas = root.GetComponent<Canvas>();
            if (_canvas == null) _canvas = root.AddComponent<Canvas>();
            _canvas.overrideSorting = true;
            _group = root.GetComponent<CanvasGroup>();
            if (_group == null) _group = root.AddComponent<CanvasGroup>();
            _raycaster = root.GetComponent<GraphicRaycaster>();
            if (_raycaster == null) _raycaster = root.AddComponent<GraphicRaycaster>();
            _transition = root.GetComponent<IUiTransition>() ?? defaultTransitionFactory?.Invoke(root);
        }

        public object ViewRoot => _root;

        public void SetLayerAndOrder(UiLayer layer, int order)
        {
            ThrowIfDisposed();
            _canvas.sortingOrder = order;
        }

        public void SetVisible(bool visible, bool occluded)
        {
            ThrowIfDisposed();
            _canvas.enabled = visible && !occluded;
            _raycaster.enabled = visible && !occluded;
        }

        public void SetInteractable(bool interactable)
        {
            ThrowIfDisposed();
            _group.interactable = interactable;
            _group.blocksRaycasts = interactable;
        }

        public ValueTask PlayTransitionAsync(UiTransitionPhase phase, CancellationToken ct)
        {
            ThrowIfDisposed();
            return _transition == null ? default : _transition.PlayAsync(phase, ct);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            UnityEngine.Object.Destroy(_root);
            Interlocked.Exchange(ref _lease, null)?.Dispose();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(UguiViewInstance));
        }
    }
}
