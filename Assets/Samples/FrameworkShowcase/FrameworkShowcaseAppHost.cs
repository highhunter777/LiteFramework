using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Boot;
using LiteFramework.Core.Clock;
using LiteFramework.Core.Event;
using LiteFramework.Core.Scope;
using LiteFramework.Core.Settings;
using LiteFramework.Localization.Core;
using LiteFramework.Localization.Core.Contracts;
using LiteFramework.Config.Core;
using LiteFramework.Serialization.Newtonsoft;
using LiteFramework.Core.Vfs;
using LiteFramework.Core.Threading;
using LiteFramework.Unity.Host;
using LiteFramework.UI.Ugui;
using UnityEngine;

namespace LiteFramework.Samples.FrameworkShowcase
{
    /// <summary>通过显式启动步骤组合 Showcase 的服务与演示场景。</summary>
    public sealed class FrameworkShowcaseAppHost : AppHostBase
    {
        [SerializeField] private UguiRecycledListView _eventLogList;

        /// <summary>读取场景中已配置的循环事件列表。</summary>
        public UguiRecycledListView EventLogList => _eventLogList;
        /// <summary>保存当前演示所需的玩家设置。</summary>
        public sealed class ShowcaseConfig
        {
            public float MasterVolume { get; set; } = 0.8f;
            public int TargetHealth { get; set; } = 100;
        }

        private sealed class ConfigSource : IConfigSource<ShowcaseConfig>
        {
            private int _version;
            public ValueTask<ConfigLoadResult<ShowcaseConfig>> LoadAsync(CancellationToken ct = default)
            {
                ct.ThrowIfCancellationRequested();
                _version++;
                return new ValueTask<ConfigLoadResult<ShowcaseConfig>>(new ConfigLoadResult<ShowcaseConfig>(
                    new ShowcaseConfig { MasterVolume = 0.8f, TargetHealth = 100 + _version }, _version.ToString()));
            }
        }

        /// <summary>创建由内存提供的中英文界面词条。</summary>
        private sealed class ShowcaseLocalizationSource : ILocalizationSource
        {
            public ValueTask<IReadOnlyDictionary<string, string>> LoadAsync(string locale, CancellationToken ct = default)
            {
                IReadOnlyDictionary<string, string> table = locale == "zh-CN"
                    ? new Dictionary<string, string> { ["title"] = "框架组合演示", ["settings"] = "设置与存档", ["strike"] = "重击", ["burn"] = "灼烧", ["cleanse"] = "净化" }
                    : new Dictionary<string, string> { ["title"] = "Framework Showcase", ["settings"] = "Settings & Save", ["strike"] = "Strike", ["burn"] = "Burn", ["cleanse"] = "Cleanse" };
                return new ValueTask<IReadOnlyDictionary<string, string>>(table);
            }
        }

        /// <summary>公开组合完成后的运行时服务和可观测状态。</summary>
        public ShowcaseRuntime Runtime { get; private set; }

        protected override void ConfigureBoot(AppHostContext context)
        {
            LifetimeScope lifetime = context.Lifetime;
            EventBus events = lifetime.Register(new EventBus());
            var settingsFileSystem = lifetime.Register(new LocalVirtualFileSystem(new ShowcasePathProvider(Path.Combine(Application.persistentDataPath, "FrameworkShowcase"))));
            var serializer = new NewtonsoftJsonSerializer();
            ISettingService settings = lifetime.Register(new SettingService(settingsFileSystem, serializer));
            var config = lifetime.Register(new ConfigSnapshotService<ShowcaseConfig>(new ConfigSource(), eventBus: events));
            ILocalizationService localization = new LocalizationService(new ShowcaseLocalizationSource(), "en-US", eventBus: events);
            var runtime = gameObject.AddComponent<ShowcaseRuntime>();
            runtime.Initialize(lifetime, settings, serializer, config, localization, new FixedStepClock(), _eventLogList);
            Runtime = runtime;
            context.AddBootStep(new ShowcaseBootStep(runtime, localization, config));
            context.AddTickable(runtime);
        }

        /// <summary>启动词表、配置和本地演示服务。</summary>
        private sealed class ShowcaseBootStep : IBootStep
        {
            private readonly ShowcaseRuntime _runtime;
            private readonly ILocalizationService _localization;
            private readonly ConfigSnapshotService<ShowcaseConfig> _config;
            public ShowcaseBootStep(ShowcaseRuntime runtime, ILocalizationService localization, ConfigSnapshotService<ShowcaseConfig> config)
            { _runtime = runtime; _localization = localization; _config = config; }
            public string Name => "启动组合演示服务";
            public float Weight => 1;
            public async ValueTask ExecuteAsync(CancellationToken ct = default)
            {
                await _runtime.Settings.LoadAsync(ct);
                await _localization.SetLocaleAsync("zh-CN", ct);
                await _config.LoadAsync(ct);
                await _runtime.StartAsync();
            }
        }

        /// <summary>为本地虚拟文件系统限定 Showcase 存档目录。</summary>
        private sealed class ShowcasePathProvider : IPathProvider
        {
            private readonly string _root;
            public ShowcasePathProvider(string root) => _root = root;
            public string RootPath => _root;
        }
    }
}
