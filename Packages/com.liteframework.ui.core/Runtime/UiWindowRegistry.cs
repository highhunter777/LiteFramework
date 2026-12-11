using System;
using System.Collections.Generic;
using LiteFramework.UI.Core.Contracts;

namespace LiteFramework.UI.Core
{
    /// <summary>按区分大小写的键保存窗口描述符。</summary>
    public sealed class UiWindowRegistry : IUiWindowRegistry
    {
        private readonly Dictionary<string, UiWindowDescriptor> _windows =
            new Dictionary<string, UiWindowDescriptor>(StringComparer.Ordinal);

        public void Register(UiWindowDescriptor descriptor)
        {
            if (descriptor == null) throw new ArgumentNullException(nameof(descriptor));
            _windows.Add(descriptor.Key, descriptor);
        }

        public bool TryGet(string key, out UiWindowDescriptor descriptor) => _windows.TryGetValue(key, out descriptor);
    }

    /// <summary>在未接入反馈播放服务时接收反馈键。</summary>
    public sealed class NullUiFeedbackSink : IUiFeedbackSink
    {
        public void PlayCue(string cueId) { }
    }
}
