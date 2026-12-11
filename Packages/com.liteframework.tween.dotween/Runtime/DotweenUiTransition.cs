using System;
using System.Threading;
using System.Threading.Tasks;
using DG.Tweening;
using LiteFramework.UI.Core.Contracts;
using UnityEngine;

namespace LiteFramework.Tween.Dotween
{
    /// <summary>使用非缩放时间播放窗口透明度、缩放和位移转场。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform), typeof(CanvasGroup))]
    public sealed class DotweenUiTransition : MonoBehaviour, IUiTransition
    {
        [SerializeField, Min(0f)] private float _duration = 0.2f;
        [SerializeField] private Vector3 _hiddenScale = new Vector3(0.96f, 0.96f, 1f);
        [SerializeField] private Vector2 _hiddenOffset = new Vector2(0f, -12f);

        private CanvasGroup _group;
        private RectTransform _rect;
        private Sequence _sequence;
        private Vector3 _restScale;
        private Vector2 _restPosition;
        private bool _shownAfterTransition;

        public async ValueTask PlayAsync(UiTransitionPhase phase, CancellationToken ct)
        {
            if (this == null) throw new ObjectDisposedException(nameof(DotweenUiTransition));
            StopTransition();
            if (_group == null) _group = GetComponent<CanvasGroup>();
            if (_rect == null) _rect = GetComponent<RectTransform>();

            _restScale = _rect.localScale;
            _restPosition = _rect.anchoredPosition;
            _shownAfterTransition = phase == UiTransitionPhase.Enter || phase == UiTransitionPhase.Resume;

            if (ct.IsCancellationRequested || _duration <= 0f)
            {
                ApplyEndState();
                ct.ThrowIfCancellationRequested();
                return;
            }

            _group.alpha = _shownAfterTransition ? 0f : _group.alpha;
            if (_shownAfterTransition)
            {
                _rect.localScale = Vector3.Scale(_restScale, _hiddenScale);
                _rect.anchoredPosition = _restPosition + _hiddenOffset;
            }

            Sequence sequence = DOTween.Sequence().SetUpdate(true).SetAutoKill(false).SetRecyclable(false);
            _sequence = sequence;
            try
            {
                sequence.Join(_group.DOFade(_shownAfterTransition ? 1f : 0f, _duration));
                sequence.Join(_rect.DOScale(_shownAfterTransition ? _restScale : Vector3.Scale(_restScale, _hiddenScale), _duration));
                sequence.Join(_rect.DOAnchorPos(_shownAfterTransition ? _restPosition : _restPosition + _hiddenOffset, _duration));
                sequence.Play();
                await sequence.AwaitAsync(ct);
            }
            finally
            {
                if (ReferenceEquals(_sequence, sequence)) StopTransition();
            }
        }

        private void OnDestroy() => StopTransition();

        private void StopTransition()
        {
            Sequence sequence = _sequence;
            if (sequence == null) return;
            _sequence = null;
            try { sequence.Kill(); }
            finally { ApplyEndState(); }
        }

        private void ApplyEndState()
        {
            if (_group != null) _group.alpha = _shownAfterTransition ? 1f : 0f;
            if (_rect == null) return;
            _rect.localScale = _restScale;
            _rect.anchoredPosition = _restPosition;
        }
    }
}
