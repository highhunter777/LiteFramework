using System;
using System.Collections.Generic;
using System.Threading;
using LiteFramework.UI.Core.Contracts;

namespace LiteFramework.UI.Core
{
    /// <summary>保存视图身份以及某轮展示的状态。</summary>
    internal sealed class UiWindowEntry
    {
        public UiWindowEntry(UiWindowDescriptor descriptor, IUiViewInstance view)
        {
            Descriptor = descriptor;
            View = view;
        }

        public readonly Guid Id = Guid.NewGuid();
        public readonly UiWindowDescriptor Descriptor;
        public readonly IUiViewInstance View;
        public long DisplayGeneration;
        public CancellationTokenSource DisplayCancellation;
        public UiWindowContext Context;
        public IUiWindowController Controller;
        public bool Occluded;
    }

    /// <summary>维护分层窗口栈并计算排序、遮挡与模态交互。</summary>
    internal sealed class UiStackTracker
    {
        public const int OrderStride = 100;
        private readonly List<UiWindowEntry> _entries = new List<UiWindowEntry>();

        public int Count => _entries.Count;

        public void Add(UiWindowEntry entry)
        {
            int index = _entries.FindLastIndex(current => current.Descriptor.Layer <= entry.Descriptor.Layer);
            _entries.Insert(index + 1, entry);
        }

        public bool Remove(UiWindowEntry entry) => _entries.Remove(entry);

        public UiWindowEntry FindTop(Predicate<UiWindowEntry> predicate) => _entries.FindLast(predicate);

        public void Apply(UiWindowEntry opening, List<(UiWindowEntry Entry, UiTransitionPhase Phase)> changes)
        {
            int fullscreen = _entries.FindLastIndex(entry => entry.Descriptor.Mode == UiWindowMode.FullScreen);
            int modal = _entries.FindLastIndex(entry =>
                entry.Descriptor.Mode == UiWindowMode.Modal &&
                (_entries.IndexOf(entry) >= fullscreen || entry.Descriptor.Layer == UiLayer.System));

            int order = -OrderStride;
            foreach (UiWindowEntry entry in _entries)
            {
                order = Math.Max((int)entry.Descriptor.Layer, order + OrderStride);
                entry.View.SetLayerAndOrder(entry.Descriptor.Layer, order);
            }

            for (int index = _entries.Count - 1; index >= 0; index--)
            {
                UiWindowEntry entry = _entries[index];
                bool occluded = index < fullscreen && entry.Descriptor.Layer != UiLayer.System;
                if (entry != opening && entry.Occluded != occluded)
                    changes?.Add((entry, occluded ? UiTransitionPhase.Pause : UiTransitionPhase.Resume));

                entry.Occluded = occluded;
                entry.View.SetVisible(true, occluded);
                entry.View.SetInteractable(!occluded && index >= modal && entry != opening);
            }
        }
    }
}
