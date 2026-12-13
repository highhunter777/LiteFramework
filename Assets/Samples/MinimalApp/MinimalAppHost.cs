using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Boot;
using LiteFramework.Core.Logging;
using LiteFramework.Core.Scope;
using LiteFramework.Unity.Asset;
using LiteFramework.Unity.Host;
using LiteFramework.Unity.Logging;
using LiteFramework.Unity.Pool;
using UnityEngine;
using ILogger = LiteFramework.Core.Logging.ILogger;

namespace LiteFramework.Samples.MinimalApp
{
    /// <summary>
    /// 配置并启动最小示例应用。
    /// </summary>
    public sealed class MinimalAppHost : AppHostBase
    {
        public GameObjectPool Pool { get; private set; }

        protected override void ConfigureBoot(AppHostContext context)
        {
            LifetimeScope lifetime = context.Lifetime;
            IAssetService assets = lifetime.Register(new ResourcesAssetService());
            ILogger log = new LoggerFactory(new ILogSink[] { new UnityLogSink() }).CreateLogger(nameof(MinimalAppHost));
            context.AddBootStep(new LoadSampleResource(this, lifetime, assets, log));
        }

        /// <summary>
        /// 在应用启动时加载并持有示例资源。
        /// </summary>
        private sealed class LoadSampleResource : IBootStep
        {
            private readonly MinimalAppHost _host;
            private readonly LifetimeScope _lifetime;
            private readonly IAssetService _assets;
            private readonly ILogger _log;

            public LoadSampleResource(MinimalAppHost host, LifetimeScope lifetime, IAssetService assets, ILogger log)
            {
                _host = host;
                _lifetime = lifetime;
                _assets = assets;
                _log = log;
            }

            public string Name => "Load sample prefab";
            public float Weight => 1f;

            public async ValueTask ExecuteAsync(CancellationToken ct = default)
            {
                var lease = _lifetime.Register(await _assets.LoadAsync<GameObject>(new AssetKey("MinimalApp/BootstrapCube"), ct));
                var pool = _lifetime.Register(new GameObjectPool(lease));
                pool.Prewarm(1);
                _host.Pool = pool;
                _log.Write(LogLevel.Info, "Sample prefab pool is ready.");
            }
        }
    }
}
