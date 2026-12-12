using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace LiteFramework.UI.Ugui
{
    /// <summary>使用 RectTransform 槽位复用可见滚动列表条目。</summary>
    [RequireComponent(typeof(ScrollRect))]
    public sealed class UguiRecycledListView : MonoBehaviour
    {
        [SerializeField] private RectTransform _content;
        [SerializeField] private RectTransform _itemTemplate;
        [SerializeField, Min(1)] private int _columns = 1;
        [SerializeField, Min(1)] private int _rows = 1;
        [SerializeField, Min(0)] private int _buffer = 1;
        [SerializeField] private float _spacingX;
        [SerializeField] private float _spacingY;

        private readonly List<RectTransform> _items = new List<RectTransform>();
        private ScrollRect _scroll;
        private RecycledListViewport _viewport;
        private int _itemCount;
        private int _firstIndex;
        private float _templateWidth;
        private float _templateHeight;

        public Action<RectTransform, int> OnBindItem { get; set; }
        public Action<RectTransform, int> OnRecycleItem { get; set; }

        private void Awake()
        {
            _scroll = GetComponent<ScrollRect>();
            if (_content == null) _content = _scroll.content;
            _scroll.onValueChanged.AddListener(OnScroll);
            Configure();
        }

        private void OnDestroy()
        {
            if (_scroll != null) _scroll.onValueChanged.RemoveListener(OnScroll);
        }

        public void SetItemCount(int count)
        {
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            _itemCount = count;
            Configure();
            ResizeContent();
            RefreshVisible();
        }

        public void RefreshVisible()
        {
            EnsureInitialized();
            ResizePool();
            int first = _viewport.GetFirstVisible(_itemCount, GetOffset());
            int last = _viewport.GetLastVisible(_itemCount, _scroll.viewport.rect.width,
                _scroll.viewport.rect.height, GetOffset());
            _firstIndex = first;

            for (int slot = 0; slot < _items.Count; slot++)
            {
                RectTransform item = _items[slot];
                int index = first + slot;
                bool visible = index <= last && index < _itemCount;
                if (!visible)
                {
                    if (item.gameObject.activeSelf)
                    {
                        OnRecycleItem?.Invoke(item, index);
                        item.gameObject.SetActive(false);
                    }
                    continue;
                }

                RecycledListSlot position = _viewport.GetSlot(slot, index);
                item.anchoredPosition = new Vector2(position.X, position.Y);
                if (!item.gameObject.activeSelf) item.gameObject.SetActive(true);
                OnBindItem?.Invoke(item, index);
            }
        }

        public void ScrollToIndex(int index)
        {
            EnsureInitialized();
            if (index < 0 || index >= _itemCount) throw new ArgumentOutOfRangeException(nameof(index));
            float offset = (index / (_viewport.Vertical ? _columns : _rows)) *
                (_viewport.Vertical ? _templateHeight + _spacingY : _templateWidth + _spacingX);
            if (_viewport.Vertical)
                _scroll.verticalNormalizedPosition = Mathf.Clamp01(1f - offset /
                    Mathf.Max(1f, _viewport.GetContentLength(_itemCount) - _scroll.viewport.rect.height));
            else
                _scroll.horizontalNormalizedPosition = Mathf.Clamp01(offset /
                    Mathf.Max(1f, _viewport.GetContentLength(_itemCount) - _scroll.viewport.rect.width));
            RefreshVisible();
        }

        private void OnScroll(Vector2 _) => RefreshVisible();

        private void Configure()
        {
            if (_content == null || _itemTemplate == null || _scroll == null) return;
            _templateWidth = _itemTemplate.rect.width;
            _templateHeight = _itemTemplate.rect.height;
            _viewport = new RecycledListViewport(_scroll.vertical, _columns, _rows,
                _templateWidth, _templateHeight, _spacingX, _spacingY, _buffer);
        }

        private void EnsureInitialized()
        {
            if (_scroll == null)
            {
                _scroll = GetComponent<ScrollRect>();
                if (_content == null) _content = _scroll.content;
            }
            Configure();
            if (_viewport == null) throw new InvalidOperationException("循环列表尚未配置内容根节点和条目模板。");
        }

        private float GetOffset()
        {
            float normalized = _scroll.vertical ? 1f - _scroll.verticalNormalizedPosition :
                _scroll.horizontalNormalizedPosition;
            float content = _viewport.GetContentLength(_itemCount);
            float viewport = _scroll.vertical ? _scroll.viewport.rect.height : _scroll.viewport.rect.width;
            return normalized * Mathf.Max(0f, content - viewport);
        }

        private void ResizeContent()
        {
            if (_content == null || _viewport == null) return;
            if (_scroll.vertical) _content.sizeDelta = new Vector2(_content.sizeDelta.x, _viewport.GetContentLength(_itemCount));
            else _content.sizeDelta = new Vector2(_viewport.GetContentLength(_itemCount), _content.sizeDelta.y);
        }

        private void ResizePool()
        {
            int required = _viewport.GetPoolSize(_scroll.viewport.rect.width, _scroll.viewport.rect.height);
            while (_items.Count < required)
            {
                RectTransform item = Instantiate(_itemTemplate, _content, false);
                item.gameObject.SetActive(false);
                _items.Add(item);
            }
            while (_items.Count > required)
            {
                int last = _items.Count - 1;
                OnRecycleItem?.Invoke(_items[last], _firstIndex + last);
                Destroy(_items[last].gameObject);
                _items.RemoveAt(last);
            }
        }
    }
}
