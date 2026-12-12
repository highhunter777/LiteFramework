using System;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.UI.Core.Contracts;
using UnityEngine;
using UnityEngine.EventSystems;

namespace LiteFramework.UI.Ugui
{
    /// <summary>以 CanvasGroup 与 RectTransform 属性播放可取消的窗口转场。</summary>
    [RequireComponent(typeof(CanvasGroup))]
    public sealed class UguiCanvasTransition : MonoBehaviour, IUiTransition
    {
        [SerializeField] private AnimationCurve _curve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        [SerializeField, Min(0f)] private float _duration = 0.2f;
        [SerializeField] private Vector3 _enterScale = new Vector3(0.96f, 0.96f, 1f);
        [SerializeField] private Vector2 _enterOffset = new Vector2(0f, -12f);

        private CanvasGroup _group;
        private RectTransform _rect;
        private Vector3 _shownPosition;
        private const float HiddenAlpha = 0f;

        private void Awake()
        {
            _group = GetComponent<CanvasGroup>();
            _rect = transform as RectTransform;
            _shownPosition = _rect.anchoredPosition3D;
        }

        public async ValueTask PlayAsync(UiTransitionPhase phase, CancellationToken ct)
        {
            if (_group == null) Awake();
            bool entering = phase == UiTransitionPhase.Enter || phase == UiTransitionPhase.Resume;
            float from = entering ? HiddenAlpha : 1f;
            float to = entering ? 1f : HiddenAlpha;
            float elapsed = 0f;
            try
            {
                _group.alpha = from;
                _rect.localScale = entering ? _enterScale : Vector3.one;
                _rect.anchoredPosition3D = entering
                    ? _shownPosition + (Vector3)_enterOffset
                    : _shownPosition;
                while (elapsed < _duration)
                {
                    ct.ThrowIfCancellationRequested();
                    await NextFrameAsync(ct);
                    elapsed += Time.unscaledDeltaTime;
                    float progress = Mathf.Clamp01(_duration <= 0f ? 1f : elapsed / _duration);
                    float amount = _curve == null ? progress : _curve.Evaluate(progress);
                    _group.alpha = Mathf.Lerp(from, to, amount);
                    _rect.localScale = Vector3.Lerp(entering ? _enterScale : Vector3.one,
                        entering ? Vector3.one : _enterScale, amount);
                    _rect.anchoredPosition3D = entering
                        ? _shownPosition + Vector3.Lerp((Vector3)_enterOffset, Vector3.zero, amount)
                        : _shownPosition + (Vector3)_enterOffset * (1f - amount);
                }
                _group.alpha = to;
                _rect.localScale = Vector3.one;
                _rect.anchoredPosition3D = _shownPosition;
            }
            catch (OperationCanceledException)
            {
                _group.alpha = entering ? 1f : 0f;
                _rect.localScale = Vector3.one;
                _rect.anchoredPosition3D = _shownPosition;
                throw;
            }
        }

        private static async Task NextFrameAsync(CancellationToken ct)
        {
            await Task.Yield();
            ct.ThrowIfCancellationRequested();
        }
    }

    /// <summary>在屏幕安全区域内调整矩形变换锚点。</summary>
    [ExecuteAlways]
    public sealed class SafeAreaFitter : MonoBehaviour
    {
        private RectTransform _rect;
        private Rect _lastSafeArea;

        private void OnEnable() => ApplySafeArea();

        private void Update()
        {
            if (_lastSafeArea != Screen.safeArea) ApplySafeArea();
        }

        private void ApplySafeArea()
        {
            if (_rect == null) _rect = transform as RectTransform;
            int width = Screen.width;
            int height = Screen.height;
            if (_rect == null || width <= 0 || height <= 0) return;
            _lastSafeArea = Screen.safeArea;
            Vector2 minimum = _lastSafeArea.position;
            Vector2 maximum = _lastSafeArea.position + _lastSafeArea.size;
            minimum.x /= width;
            minimum.y /= height;
            maximum.x /= width;
            maximum.y /= height;
            _rect.anchorMin = minimum;
            _rect.anchorMax = maximum;
        }
    }

    /// <summary>在可选择控件被点击时发送配置的反馈键。</summary>
    [RequireComponent(typeof(UnityEngine.UI.Selectable))]
    public sealed class UguiClickCue : MonoBehaviour, IPointerClickHandler
    {
        [SerializeField] private string _cueId;
        private IUiFeedbackSink _sink;
        private UnityEngine.UI.Selectable _selectable;

        private void Awake() => _selectable = GetComponent<UnityEngine.UI.Selectable>();

        public void Initialize(IUiFeedbackSink sink) => _sink = sink ?? throw new ArgumentNullException(nameof(sink));

        public void OnPointerClick(PointerEventData eventData) => Play();

        private void Play()
        {
            if (_selectable != null && !_selectable.IsInteractable()) return;
            if (!string.IsNullOrWhiteSpace(_cueId)) _sink?.PlayCue(_cueId);
        }
    }
}
