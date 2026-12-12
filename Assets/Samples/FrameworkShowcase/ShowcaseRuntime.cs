using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Async.UniTask;
using LiteFramework.Audio.Core;
using LiteFramework.Audio.Core.Contracts;
using LiteFramework.Audio.Unity;
using LiteFramework.Audio.UiBridge;
using LiteFramework.Config.Core;
using LiteFramework.Core.Asset;
using LiteFramework.Core.Clock;
using LiteFramework.Core.Scope;
using LiteFramework.Core.Serialization;
using LiteFramework.Core.Settings;
using LiteFramework.Core.Threading;
using LiteFramework.Entity.Core;
using LiteFramework.Entity.Core.Contracts;
using LiteFramework.Entity.Unity;
using LiteFramework.Gameplay.Gas.Core;
using LiteFramework.Gameplay.Gas.CueBridge;
using LiteFramework.Gameplay.Gas.Unity;
using LiteFramework.Input.Core;
using LiteFramework.Input.Core.Contracts;
using LiteFramework.Input.InputSystem;
using LiteFramework.Input.UiBridge;
using LiteFramework.Localization.Core.Contracts;
using LiteFramework.Network.Contracts;
using LiteFramework.Network.Custom;
using LiteFramework.Serialization.Newtonsoft;
using LiteFramework.Tween.Dotween;
using LiteFramework.UI.Core;
using LiteFramework.UI.Core.Contracts;
using LiteFramework.UI.Mvp;
using LiteFramework.UI.Mvvm;
using LiteFramework.UI.Ugui;
using LiteFramework.Vfx.Unity;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace LiteFramework.Samples.FrameworkShowcase
{
    /// <summary>集中呈现组合服务状态并提供一键交互入口。</summary>
    public sealed class ShowcaseRuntime : MonoBehaviour, ITickable
    {
        /// <summary>集中定义演示资源的加载键。</summary>
        private static class ShowcaseAssetKeys
        {
            public static readonly AssetKey HitClip = new AssetKey("showcase.hit");
            public static readonly AssetKey Vfx = new AssetKey("showcase.vfx");
            public static readonly AssetKey Target = new AssetKey("showcase.target");
            public static readonly AssetKey Settings = new AssetKey("showcase.settings");
        }

        private sealed class Assets : IAssetService
        {
            private readonly Dictionary<AssetKey, UnityEngine.Object> _items = new();
            public void Add(AssetKey key, UnityEngine.Object item) => _items.Add(key, item);
            public ValueTask<AssetLease<T>> LoadAsync<T>(AssetKey key, CancellationToken ct = default) where T : class
            { ct.ThrowIfCancellationRequested(); return new ValueTask<AssetLease<T>>(new AssetLease<T>((T)(object)_items[key])); }
            public async ValueTask<(bool Found, AssetLease<T> Lease)> TryLoadAsync<T>(AssetKey key, CancellationToken ct = default) where T : class
            { try { return (true, await LoadAsync<T>(key, ct)); } catch (KeyNotFoundException) { return (false, default); } }
            public void ReleaseAll() { }
        }

        private sealed class ShowcaseInputMapDriver : IInputActionMapDriver
        {
            public string ActiveMap { get; private set; }
            public void SetActiveMap(string mapName) => ActiveMap = mapName;
            public void DisableAll() => ActiveMap = null;
            public string SaveBindingOverridesJson() => "{}";
            public void LoadBindingOverridesJson(string json) { }
            public void ResetBindingOverrides() { }
        }

        /// <summary>保存由界面与联机操作共同读写的存档数据。</summary>
        public sealed class SaveData
        {
            public int TargetHealth { get; set; }
            public string Locale { get; set; }
        }

        private LifetimeScope _lifetime;
        private ISettingService _settings;
        private ITextSerializer _serializer;
        private ConfigSnapshotService<FrameworkShowcaseAppHost.ShowcaseConfig> _config;
        private ILocalizationService _localization;
        private FixedStepClock _fixedClock;
        private readonly ShowcaseHudViewModel _viewModel = new();
        private readonly List<string> _log = new();
        private readonly List<AudioClip> _clips = new();
        private Assets _assets;
        private JsonSaveService _save;
        private string _saveDirectory;
        private AudioService _audio;
        private UnityVfxService _vfx;
        private EntityService _entities;
        private AbilitySystemHost _player;
        private AbilitySystemHost _target;
        private AttributeId _health;
        private AttributeId _mana;
        private GameplayTag _burnTag;
        private GameplayTag _strikeCooldownTag;
        private GameplayEffectDefinition _burn;
        private GameplayAbilitySpecHandle _strikeAbility;
        private GameplayTagRegistry _tags;
        private InMemoryNetworkPair _wire;
        private LifetimeScope _networkScope;
        private SecureEnvelopeClientTransport _secureClient;
        private SecureEnvelopeServerTransport _secureServer;
        private CustomNetworkSession _session;
        private NetworkDispatcher _dispatcher;
        private bool _sessionReady;
        private int _rtt;
        private PointerLockService _pointerLock;
        private UiPointerLockBridge _pointerBridge;
        private IDisposable _modalLease;
        private IDisposable _modalContext;
        private InputContextStack _inputContexts;
        private InputBlocker _inputBlocker;
        private InputRouter _inputRouter;
        private IDisposable _modalInputBlock;
        private IDisposable _gameplayContext;
        private Text _title;
        private Text _metrics;
        private Text _logText;
        private Text _statusText;
        private ShowcaseSettingsView _settingsView;
        private GameObject _settingsTemplate;
        private UiService _ui;
        private UiWindowHandle _modalHandle;
        private bool _weakNetwork;
        private UguiRecycledListView _eventLogList;
        private ParticleSystem _vfxPrefab;
        private GameObject _targetPrefab;
        private bool _started;
        private int _messageCount;

        private sealed class StrikeExecution : IGameplayEffectExecution
        {
            private readonly AttributeId _health;
            private readonly AttributeId _armor;
            public StrikeExecution(AttributeId health, AttributeId armor) { _health = health; _armor = armor; }
            public void Execute(in GameplayEffectExecutionContext context, ICollection<AttributeModifier> output)
            {
                float armor = context.TargetAttributes.TryGetValue(_armor, out AttributeValue value) ? value.CurrentValue : 0;
                output.Add(new AttributeModifier(_health, AttributeModifierOp.AddBase, -Mathf.Max(1, 35 - armor)));
            }
        }

        private sealed class StrikeAbility : IGameplayAbility
        {
            private readonly AbilitySystemHost _target;
            private readonly GameplayEffectDefinition _effect;
            public StrikeAbility(AbilitySystemHost target, GameplayEffectDefinition effect) { _target = target; _effect = effect; }
            public bool CanActivate(GameplayAbilityContext context) => true;
            public void Activate(GameplayAbilityContext context)
            { _target.Core.TryApplyEffect(_effect, out _, context.System); context.End(); }
            public void Tick(GameplayAbilityContext context, float fixedDeltaTime) { }
            public void Cancel(GameplayAbilityContext context) { }
            public void End(GameplayAbilityContext context) { }
        }

        /// <summary>提供闭环运行状况供集成测试读取。</summary>
        public bool IsReady => _started && _sessionReady;
        /// <summary>提供由组合根装配的设置服务。</summary>
        public ISettingService Settings => _settings;
        /// <summary>读取当前配置快照版本。</summary>
        public long ConfigVersion => _config?.CurrentSnapshot?.Version ?? 0;
        /// <summary>读取当前界面语言。</summary>
        public string Locale => _localization?.CurrentLocale;
        /// <summary>读取循环日志条目数。</summary>
        public int LogCount => _log.Count;
        /// <summary>读取最近一条服务运行日志。</summary>
        public string LastLog => _log.Count == 0 ? string.Empty : _log[_log.Count - 1];
        /// <summary>读取本地结算目标血量。</summary>
        public float TargetHealth => _target != null ? _target.Core.Attributes.Get(_health).CurrentValue : 0;
        /// <summary>读取玩家当前生命值。</summary>
        public float PlayerHealth => _player != null ? _player.Core.Attributes.Get(_health).CurrentValue : 0;
        /// <summary>读取玩家当前魔力值。</summary>
        public float PlayerMana => _player != null ? _player.Core.Attributes.Get(_mana).CurrentValue : 0;
        /// <summary>读取重击技能冷却标签是否生效。</summary>
        public bool StrikeCooldownActive => _player != null && _player.Core.Tags.HasTag(_strikeCooldownTag);
        /// <summary>读取持续灼烧的当前叠层。</summary>
        public int BurnStacks => _target == null ? 0 : _target.CaptureSnapshot().ActiveEffects.Count == 0 ? 0 : _target.CaptureSnapshot().ActiveEffects[0].StackCount;
        /// <summary>读取活跃的指针解锁租约数量。</summary>
        public int ActivePointerLeases => _pointerLock?.ActiveUnlockCount ?? 0;
        /// <summary>读取安全回环会话连接状态。</summary>
        public bool IsEncryptedSessionConnected => _session?.State == ConnectionState.Connected;
        /// <summary>读取弱网延迟与丢包模式状态。</summary>
        public bool WeakNetworkEnabled => _weakNetwork;
        /// <summary>读取 GAS 提示媒体播放次数。</summary>
        public int CueCount { get; private set; }
        /// <summary>读取结算端收到的加密技能消息数量。</summary>
        public int NetworkDispatchCount { get; private set; }
        /// <summary>读取最近网络往返时间。</summary>
        public int RttMs => _rtt;
        /// <summary>暴露 MVVM 绑定属性供 HUD 订阅。</summary>
        public IReadOnlyBindable<string> Status => _viewModel.Status.AsReadOnly();

        /// <summary>接收应用根拥有的服务并在场景中建立表现层。</summary>
        public void Initialize(LifetimeScope lifetime, ISettingService settings, ITextSerializer serializer,
            ConfigSnapshotService<FrameworkShowcaseAppHost.ShowcaseConfig> config, ILocalizationService localization,
            FixedStepClock fixedClock, UguiRecycledListView eventLogList)
        {
            _lifetime = lifetime; _settings = settings; _serializer = serializer;
            _config = config; _localization = localization; _fixedClock = fixedClock; _eventLogList = eventLogList;
        }

        /// <summary>装配音频、输入、实体、玩法、网络与运行时视图。</summary>
        public async Task StartAsync()
        {
            if (_started) return;
            _started = true;
            _assets = new Assets();
            CreateProceduralAssets();
            _saveDirectory = Path.Combine(Application.persistentDataPath, "FrameworkShowcase", "Saves");
            _save = new JsonSaveService(new AtomicFileSaveStore(_saveDirectory), _serializer);
            ConfigureAudio();
            ConfigureGameplay();
            ConfigureNetwork();
            ConfigureInput();
            CreateHud();
            await SpawnTargetAsync();
            _viewModel.Status.Value = "AES-GCM 本地回环连接中";
            AddLog("启动完成：配置、词表、音频、网络与玩法服务已装配");
        }

        /// <summary>每帧推进固定时钟与已加密的回环会话。</summary>
        public void Tick(float deltaTime)
        {
            if (!_started || _session == null) return;
            _fixedClock.Advance(deltaTime, step => { _player?.Core.Tick(step); _target?.Core.Tick(step); });
            _wire.AdvanceTime(TimeSpan.FromSeconds(deltaTime));
            _session.Tick(deltaTime);
            _secureServer.TickIncoming();
            _secureServer.TickOutgoing();
            _sessionReady = _session.State == ConnectionState.Connected;
            if (_sessionReady) _viewModel.Status.Value = "AES-GCM 本地回环已连接 · YooAsset 编辑器模拟 · HybridCLR 可选未加载";
            _inputRouter.Refresh();
            if (_settingsView != null) _settingsView.SetTitle(_localization.Get("settings"));
            RefreshHud();
        }

        /// <summary>递增配置版本并发布新的配置快照。</summary>
        public async Task ReloadConfigAsync()
        {
            await _config.ReloadAsync();
            AddLog("配置热刷版本 " + ConfigVersion);
        }

        /// <summary>切换语言并即时刷新界面。</summary>
        public async Task ToggleLocaleAsync()
        {
            await _localization.SetLocaleAsync(Locale == "zh-CN" ? "en-US" : "zh-CN");
            RefreshHud();
            AddLog("界面语言已切换至 " + Locale);
        }

        /// <summary>打开演示设置窗口并申请临时解锁租约。</summary>
        public async Task OpenModalAsync()
        {
            if (_modalLease != null) return;
            _modalLease = _pointerBridge.AcquireModalScope("演示设置窗口");
            _modalContext = _inputContexts.PushContext("ShowcaseModal");
            _modalInputBlock = _inputBlocker.AcquireBlock(new InputBlockerKey("ShowcaseModal", "设置窗口打开"));
            _inputRouter.Refresh();
            _modalHandle = await _ui.OpenAsync("settings");
            AddLog("设置窗口打开，指针已解锁");
        }

        /// <summary>关闭演示设置窗口并释放指针租约。</summary>
        public async Task CloseModalAsync()
        {
            if (_modalLease == null) return;
            await _ui.CloseAsync(_modalHandle);
            _modalLease.Dispose(); _modalLease = null;
            _modalContext?.Dispose(); _modalContext = null;
            _modalInputBlock?.Dispose(); _modalInputBlock = null;
            _inputRouter.Refresh();
            AddLog("设置窗口关闭，指针锁定已恢复");
        }

        /// <summary>发送经过 AES-GCM 加密的重击指令。</summary>
        public void SendStrike() => SendAbility(1);
        /// <summary>发送经过 AES-GCM 加密的灼烧指令。</summary>
        public void SendBurn() => SendAbility(2);
        /// <summary>发送经过 AES-GCM 加密的净化指令。</summary>
        public void SendCleanse() => SendAbility(3);

        /// <summary>执行原子存档后故意损坏主档并读取备份。</summary>
        public async Task<SaveData> SaveThenRestoreBackupAsync()
        {
            var value = new SaveData { TargetHealth = Mathf.RoundToInt(TargetHealth), Locale = Locale };
            await _save.SaveAsync("showcase", value, 1);
            await _save.SaveAsync("showcase", new SaveData { TargetHealth = 1, Locale = Locale }, 1);
            await File.WriteAllTextAsync(Path.Combine(_saveDirectory, "showcase.sav"), "{corrupt");
            SaveData restored = await _save.LoadAsync<SaveData>("showcase", 1);
            await _settings.SaveAsync();
            AddLog("主档损坏，已从 .bak 恢复血量 " + restored.TargetHealth);
            return restored;
        }

        /// <summary>将确定性弱网延迟与丢包率应用到双向链路。</summary>
        public void ToggleWeakNetwork(bool enabled)
        {
            if (_wire == null) return;
            _weakNetwork = enabled;
            ConfigureNetwork();
            AddLog(enabled ? "弱网演示已启用（延迟 180 ms、丢包 15%）" : "弱网演示已关闭");
        }

        internal void BindSettingsView(ShowcaseSettingsView view) => _settingsView = view;
        internal void UnbindSettingsView(ShowcaseSettingsView view)
        {
            if (_settingsView == view) _settingsView = null;
        }

        private void CreateProceduralAssets()
        {
            AudioClip hit = AudioClip.Create("合成安全提示音", 2048, 1, 22050, false);
            float[] samples = new float[2048]; for (int i = 0; i < samples.Length; i++) samples[i] = Mathf.Sin(i * 0.08f) * (1 - i / 2048f) * 0.08f;
            hit.SetData(samples, 0); _clips.Add(hit); _assets.Add(ShowcaseAssetKeys.HitClip, hit);
            _vfxPrefab = new GameObject("程序化粒子特效").AddComponent<ParticleSystem>();
            _vfxPrefab.transform.SetParent(transform, false);
            _vfxPrefab.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _vfxPrefab.main; main.playOnAwake = false; main.duration = 0.25f; main.startLifetime = 0.2f; main.startSpeed = 1.5f; main.startSize = 0.2f;
            main.maxParticles = 24; main.loop = false;
            var emission = _vfxPrefab.emission; emission.rateOverTime = 0; emission.SetBursts(new[] { new ParticleSystem.Burst(0, 12) });
            _assets.Add(ShowcaseAssetKeys.Vfx, _vfxPrefab.gameObject);
            _vfxPrefab.gameObject.SetActive(false);
            _targetPrefab = GameObject.CreatePrimitive(PrimitiveType.Capsule); _targetPrefab.name = "程序化训练标靶";
            _targetPrefab.transform.SetParent(transform, false);
            _targetPrefab.GetComponent<Collider>().enabled = false;
            _targetPrefab.AddComponent<ShowcaseTargetView>();
            _assets.Add(ShowcaseAssetKeys.Target, _targetPrefab);
            _targetPrefab.SetActive(false);
        }

        private void ConfigureAudio()
        {
            var backend = _lifetime.Register(new UnityAudioBackend(_assets));
            var registry = new AudioCueRegistry();
            registry.Register(new AudioCueDescriptor("hit", ShowcaseAssetKeys.HitClip, AudioBus.Sfx));
            registry.Register(new AudioCueDescriptor("ui.open", ShowcaseAssetKeys.HitClip, AudioBus.Ui));
            registry.Register(new AudioCueDescriptor("ui.close", ShowcaseAssetKeys.HitClip, AudioBus.Ui));
            _audio = _lifetime.Register(new AudioService(registry, backend, new SystemTimeProvider()));
            _audio.SetBusVolume(AudioBus.Master, _settings.Get("audio.masterVolume", 0.8f).Value);
            _ = new UiAudioFeedbackSink(_audio);
            _ = new UiAudioLifecycleHook(_audio);
            _vfx = _lifetime.Register(new UnityVfxService(_assets));
        }

        private void ConfigureGameplay()
        {
            _tags = new GameplayTagRegistry();
            GameplayTag hitCue = _tags.Register("Cue.Hit"); GameplayTag burnCue = _tags.Register("Cue.Burn"); _burnTag = _tags.Register("Effect.Burn");
            _health = new AttributeId("Health"); _mana = new AttributeId("Mana"); var armor = new AttributeId("Armor");
            var playerObject = new GameObject("玩家 GAS 宿主"); playerObject.transform.SetParent(transform, false);
            var playerAttributes = new AttributeSet(); playerAttributes.Register(_health, 100); playerAttributes.Register(_mana, 100);
            _player = playerObject.AddComponent<AbilitySystemHost>(); _player.Initialize(_tags, playerAttributes, 1);
            var targetObject = new GameObject("木桩 GAS 宿主"); targetObject.transform.SetParent(transform, false);
            var targetAttributes = new AttributeSet(); targetAttributes.Register(_health, 500); targetAttributes.Register(armor, 10);
            _target = targetObject.AddComponent<AbilitySystemHost>(); _target.Initialize(_tags, targetAttributes, 2);
            _player.enabled = false; _target.enabled = false;
            GameplayTag strikeTag = _tags.Register("Ability.Strike");
            _strikeCooldownTag = _tags.Register("Cooldown.Strike");
            var cost = new GameplayEffectDefinition(modifiers: new[] { new AttributeModifier(_mana, AttributeModifierOp.AddBase, -10) });
            var cooldown = new GameplayEffectDefinition(GameplayEffectDurationPolicy.HasDuration, duration: 1.25f, grantedTags: new[] { _strikeCooldownTag });
            var strike = new GameplayEffectDefinition(cueTags: new[] { hitCue }, execution: new StrikeExecution(_health, armor));
            _strikeAbility = _player.Core.GrantAbility(new GameplayAbilityDefinition(new[] { strikeTag }, cost, _strikeCooldownTag, cooldown), new StrikeAbility(_target, strike));
            var router = _lifetime.Register(new GameplayCueRouter(_target.Core));
            var bridge = _lifetime.Register(new GasCueMediaBridge(router, new[] { new GasCueBinding(hitCue, ShowcaseAssetKeys.Vfx, "hit", false), new GasCueBinding(burnCue, ShowcaseAssetKeys.Vfx, "hit") }, _vfx, _audio, targetObject.transform));
            router.Register(hitCue, _ => CueCount++); router.Register(burnCue, _ => CueCount++);
            _entities = _lifetime.Register(new EntityService(new UnityEntityViewFactory(_assets, transform)));
            _ = bridge;
            _burn = new GameplayEffectDefinition(GameplayEffectDurationPolicy.HasDuration,
                new[] { new AttributeModifier(_health, AttributeModifierOp.AddBase, -2) }, duration: 12, period: 1,
                stackingPolicy: GameplayEffectStackingPolicy.AggregateByTarget, maxStacks: 5, refreshDurationOnStack: true,
                effectTags: new[] { _burnTag }, grantedTags: new[] { _burnTag }, cueTags: new[] { burnCue });
        }

        private void ConfigureInput()
        {
            _pointerLock = new PointerLockService(new UnityPointerLockDriver(), PointerLockMode.Locked);
            _pointerBridge = new UiPointerLockBridge(_pointerLock);
            _inputContexts = new InputContextStack();
            _gameplayContext = _inputContexts.PushContext("Gameplay");
            _inputBlocker = new InputBlocker();
            _inputRouter = _lifetime.Register(new InputRouter(_inputContexts, _inputBlocker, new ShowcaseInputMapDriver()));
            _ = new UiAudioFeedbackSink(_audio);
        }

        private void ConfigureNetwork()
        {
            _sessionReady = false;
            _networkScope?.Dispose();
            _networkScope = _lifetime.CreateChild("ShowcaseNetwork");
            var link = new InMemoryNetworkOptions.Link
            {
                Latency = _weakNetwork ? TimeSpan.FromMilliseconds(180) : TimeSpan.Zero,
                PacketLossRate = _weakNetwork ? 0.15 : 0
            };
            var linkOptions = new InMemoryNetworkOptions { ClientToServer = link, ServerToClient = new InMemoryNetworkOptions.Link
            { Latency = link.Latency, PacketLossRate = link.PacketLossRate } };
            _wire = _networkScope.Register(new InMemoryNetworkPair(linkOptions));
            byte[] key = { 1, 3, 5, 7, 9, 11, 13, 15, 17, 19, 21, 23, 25, 27, 29, 31 };
            var secureOptions = new SecureEnvelopeOptions(key);
            _secureClient = _networkScope.Register(new SecureEnvelopeClientTransport(_wire.Client, secureOptions));
            _secureServer = _networkScope.Register(new SecureEnvelopeServerTransport(_wire.Server, secureOptions));
            _secureServer.Start(24566);
            _dispatcher = new NetworkDispatcher();
            _dispatcher.Register(100, ProcessAbilityMessage);
            _session = _networkScope.Register(new CustomNetworkSession(_secureClient, new CustomNetworkSessionOptions { AutoReconnect = false }, _dispatcher));
            _ = _session.ConnectAsync(new NetworkEndpoint("127.0.0.1", 24566));
            _session.QualityUpdated += quality => { if (quality.HasSample) _rtt = quality.RttMs; };
            _session.OnError += error => AddLog("会话错误：" + error);
            _secureServer.OnError += (id, error) => AddLog("安全服务端错误：" + error);
            _secureServer.OnData += (id, frame, mode) =>
            {
                if (!NetworkPacketFramer.TryRead(frame, out var kind, out int message, out var payload)) return;
                if (kind != NetworkPacketFramer.FrameKind.Message)
                {
                    if (NetworkPacketFramer.TryCreateControlReply(frame, out ArraySegment<byte> controlReply))
                        _secureServer.SendTo(id, controlReply, mode);
                    return;
                }
                if (_weakNetwork && ++_messageCount % 7 == 0) return;
                NetworkDispatchCount++;
                _dispatcher.Dispatch(message, payload);
                _secureServer.SendTo(id, NetworkPacketFramer.WriteMessage(message, new ArraySegment<byte>(Encoding.UTF8.GetBytes("settled"))), mode);
            };
        }

        private void ProcessAbilityMessage(ArraySegment<byte> message)
        {
            if (message.Count == 0) return;
            switch (message.Array[message.Offset])
            {
                case 1:
                    if (_player.Core.TryActivateAbility(_strikeAbility)) AddLog("重击已通过加密结算端派发，消耗魔力并附加冷却，目标护甲减伤生效");
                    else AddLog("重击未能激活：魔力不足或技能仍在冷却");
                    break;
                case 2:
                    _target.Core.TryApplyEffect(_burn, out _, _player.Core); AddLog("灼烧已应用并叠层，周期伤害持续结算"); break;
                case 3:
                    _target.Core.TryApplyEffect(new GameplayEffectDefinition(removeEffectsWithTags: new[] { _burnTag }), out _);
                    _player.Core.TryApplyEffect(new GameplayEffectDefinition(modifiers: new[] { new AttributeModifier(_health, AttributeModifierOp.AddBase, 20) }), out _);
                    AddLog("净化已驱散灼烧并恢复玩家生命"); break;
            }
        }

        private void SendAbility(byte id)
        {
            if (!_sessionReady) { AddLog("加密会话连接中，请稍候"); return; }
            _session.Send(100, new ArraySegment<byte>(new[] { id }), DeliveryMode.ReliableOrdered);
            _messageCount++;
        }

        private async Task SpawnTargetAsync()
        {
            await new UnityFrameWaiter().NextFrameAsync();
            await UniTaskBridgeExtensions.AsUniTask(_entities.SpawnAsync(new EntityDescriptor(ShowcaseAssetKeys.Target, "targets", 2), transform));
        }

        /// <summary>在程序化标靶池中放置可复用实体视图。</summary>
        public sealed class ShowcaseTargetView : UnityEntityView
        {
            /// <summary>绑定实体并将其放置在场景组合根前方。</summary>
            public override void OnBind(EntityHandle handle, object context)
            {
                base.OnBind(handle, context);
                if (context is Transform anchor) transform.position = anchor.position + Vector3.forward * 3;
            }
        }

        private void CreateHud()
        {
            var canvasObject = new GameObject("Showcase UGUI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasObject.transform.SetParent(transform, false);
            Canvas canvas = canvasObject.GetComponent<Canvas>(); canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var root = new GameObject("HUD", typeof(RectTransform)); root.transform.SetParent(canvasObject.transform, false);
            RectTransform rootRect = (RectTransform)root.transform; rootRect.anchorMin = Vector2.zero; rootRect.anchorMax = Vector2.one; rootRect.offsetMin = new Vector2(20,20); rootRect.offsetMax = new Vector2(-20,-20);
            _title = CreateText(root.transform, "标题", new Vector2(0, 220), 28);
            _metrics = CreateText(root.transform, "实时状态", new Vector2(0, 150), 18);
            _statusText = CreateText(root.transform, "服务启动状态", new Vector2(0, 90), 15);
            _logText = _eventLogList == null ? CreateText(root.transform, "事件日志", new Vector2(0, -80), 14) : null;
            if (_eventLogList != null)
                _eventLogList.OnBindItem = (item, index) =>
                {
                    Text text = item.GetComponentInChildren<Text>(true);
                    if (text != null && index >= 0 && index < _log.Count) text.text = _log[index];
                };
            CreateButton(root.transform, "重击", new Vector2(-260, -20), SendStrike);
            CreateButton(root.transform, "灼烧", new Vector2(-100, -20), SendBurn);
            CreateButton(root.transform, "净化", new Vector2(60, -20), SendCleanse);
            CreateButton(root.transform, "设置", new Vector2(220, -20), () => _ = OpenModalAsync());
            _settingsTemplate = CreateSettingsTemplate();
            _assets.Add(ShowcaseAssetKeys.Settings, _settingsTemplate);
            _settingsTemplate.transform.SetParent(transform, false);
            var presenters = new MvpControllerFactory();
            presenters.Register("settings", () => new ShowcaseSettingsPresenter(this), view => ((GameObject)view).GetComponent<ShowcaseSettingsView>());
            var windows = new UiWindowRegistry();
            windows.Register(new UiWindowDescriptor("settings", ShowcaseAssetKeys.Settings, mode: UiWindowMode.Modal,
                openCue: "ui.open", closeCue: "ui.close"));
            var backend = _lifetime.Register(new UguiViewBackend(_assets, canvas,
                LiteFramework.Tween.Dotween.DotweenUiTransitionFactory.Create, new UiAudioFeedbackSink(_audio)));
            _ui = _lifetime.Register(new UiService(windows, backend, controllerFactory: presenters,
                lifecycleHooks: new[] { new UiAudioLifecycleHook(_audio) }));
            _title.text = _localization.Get("title");
            _lifetime.Register(_viewModel);
            _lifetime.Register(new ViewModelBaseAdapter(_viewModel.Status, _statusText));
        }

        private static Text CreateText(Transform parent, string name, Vector2 position, int size)
        {
            var item = new GameObject(name, typeof(RectTransform), typeof(Text)); item.transform.SetParent(parent, false);
            var rect = (RectTransform)item.transform; rect.sizeDelta = new Vector2(760, 70); rect.anchoredPosition = position;
            Text text = item.GetComponent<Text>(); text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); text.fontSize = size; text.color = Color.white; text.alignment = TextAnchor.MiddleCenter; return text;
        }

        private static Button CreateButton(Transform parent, string label, Vector2 position, UnityEngine.Events.UnityAction action)
        {
            var item = new GameObject(label, typeof(RectTransform), typeof(Image), typeof(Button)); item.transform.SetParent(parent, false);
            var rect = (RectTransform)item.transform; rect.sizeDelta = new Vector2(145, 46); rect.anchoredPosition = position;
            Image image = item.GetComponent<Image>(); image.color = new Color(0.12f, 0.4f, 0.62f, 0.96f);
            Button button = item.GetComponent<Button>(); button.onClick.AddListener(action);
            Text text = CreateText(item.transform, label + " 标签", Vector2.zero, 15); text.rectTransform.sizeDelta = rect.sizeDelta;
            return button;
        }

        private void RefreshHud()
        {
            if (_title == null || _target == null) return;
            _title.text = _localization.Get("title");
            _metrics.text = $"玩家 HP {_player.Core.Attributes.Get(_health).CurrentValue:0}   目标 HP {TargetHealth:0}   灼烧层数 {BurnStacks}\nAES-GCM {_session.State}   RTT {_rtt} ms   配置 v{ConfigVersion}   Cue {CueCount}";
            if (_logText != null) _logText.text = string.Join("\n", _log.ToArray());
        }

        private GameObject CreateSettingsTemplate()
        {
            var root = new GameObject("MVP 设置窗口模板", typeof(RectTransform), typeof(Image), typeof(ShowcaseSettingsView));
            ((RectTransform)root.transform).sizeDelta = new Vector2(440, 300);
            root.GetComponent<Image>().color = new Color(0.09f, 0.14f, 0.22f, 0.98f);
            Text heading = CreateText(root.transform, "设置标题", new Vector2(0, 95), 22);
            Button language = CreateButton(root.transform, "中文 / English", new Vector2(-110, 20), null);
            Button reload = CreateButton(root.transform, "热刷配置", new Vector2(110, 20), null);
            Button save = CreateButton(root.transform, "保存 / .bak 恢复", new Vector2(-110, -55), null);
            Button weak = CreateButton(root.transform, "切换弱网", new Vector2(110, -55), null);
            Button close = CreateButton(root.transform, "关闭", new Vector2(0, -120), null);
            root.GetComponent<ShowcaseSettingsView>().Initialize(heading, language, reload, save, weak, close);
            return root;
        }

        private void AddLog(string message)
        {
            _log.Add(DateTime.Now.ToString("HH:mm:ss") + "  " + message);
            if (_log.Count > 16) _log.RemoveAt(0);
            if (_logText != null) _logText.text = string.Join("\n", _log.ToArray());
            if (_eventLogList != null)
            {
                _eventLogList.SetItemCount(_log.Count);
                if (_log.Count > 0) _eventLogList.ScrollToIndex(_log.Count - 1);
            }
        }

        private void OnDestroy()
        {
            _started = false;
            _modalLease?.Dispose();
            _modalContext?.Dispose();
            _modalInputBlock?.Dispose();
            _gameplayContext?.Dispose();
            if (_assets != null)
            {
                foreach (AudioClip clip in _clips) if (clip != null) Object.Destroy(clip);
                if (_vfxPrefab != null) Object.Destroy(_vfxPrefab.gameObject);
                if (_targetPrefab != null) Object.Destroy(_targetPrefab);
            }
            if (_settingsTemplate != null) Object.Destroy(_settingsTemplate);
        }

        /// <summary>将绑定值投影到示例标题文本。</summary>
        private sealed class ViewModelBaseAdapter : IDisposable
        {
            private readonly BindableProperty<string> _property;
            private readonly Text _text;
            public ViewModelBaseAdapter(BindableProperty<string> property, Text text)
            { _property = property; _text = text; _property.Bind(Apply); }
            private void Apply(string value) { if (_text != null && string.IsNullOrEmpty(_text.text)) _text.text = value; }
            public void Dispose() => _property.Unbind(Apply);
        }
    }

    /// <summary>承载设置窗口控件并由 Presenter 绑定交互委托。</summary>
    public sealed class ShowcaseSettingsView : MonoBehaviour, IUiView
    {
        private Text _heading;
        private Button _language;
        private Button _reload;
        private Button _save;
        private Button _weak;
        private Button _close;

        /// <summary>保存代码生成的设置视图控件。</summary>
        public void Initialize(Text heading, Button language, Button reload, Button save, Button weak, Button close)
        { _heading = heading; _language = language; _reload = reload; _save = save; _weak = weak; _close = close; }
        /// <summary>更新当前语言对应的窗口标题。</summary>
        public void SetTitle(string value) { if (_heading != null) _heading.text = value; }
        /// <summary>绑定设置窗口的 MVP 用户操作。</summary>
        public void Bind(Action language, Action reload, Action save, Action weak, Action close)
        { Add(_language, language); Add(_reload, reload); Add(_save, save); Add(_weak, weak); Add(_close, close); }
        /// <summary>解除 Presenter 注册的按钮回调。</summary>
        public void Unbind()
        { Clear(_language); Clear(_reload); Clear(_save); Clear(_weak); Clear(_close); }
        private static void Add(Button button, Action action) { if (button != null) button.onClick.AddListener(() => action()); }
        private static void Clear(Button button) { if (button != null) button.onClick.RemoveAllListeners(); }
    }

    /// <summary>通过 MVP 生命周期驱动设置、配置、存档和弱网操作。</summary>
    public sealed class ShowcaseSettingsPresenter : PresenterBase<ShowcaseSettingsView>
    {
        private readonly ShowcaseRuntime _runtime;
        private bool _weakNetwork;
        /// <summary>保存设置窗口操作所需的运行时入口。</summary>
        public ShowcaseSettingsPresenter(ShowcaseRuntime runtime) => _runtime = runtime;
        protected override void OnBind()
        {
            _runtime.BindSettingsView(View);
            View.Bind(() => _ = _runtime.ToggleLocaleAsync(), () => _ = _runtime.ReloadConfigAsync(),
                () => _ = _runtime.SaveThenRestoreBackupAsync(), () =>
                {
                    _weakNetwork = !_weakNetwork;
                    _runtime.ToggleWeakNetwork(_weakNetwork);
                }, () => _ = _runtime.CloseModalAsync());
        }
        protected override void OnUnbind()
        {
            View.Unbind();
            _runtime.UnbindSettingsView(View);
        }
    }

    /// <summary>提供 HUD 状态的可观察 MVVM 属性。</summary>
    public sealed class ShowcaseHudViewModel : ViewModelBase
    {
        /// <summary>暴露组合服务启动与运行状态。</summary>
        public BindableProperty<string> Status { get; } = new("启动中");
    }
}
