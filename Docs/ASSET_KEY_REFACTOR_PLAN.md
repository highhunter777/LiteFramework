# `AssetKey` 强类型资源键重构方案

## 1. 目标与原则
在 `com.liteframework.core` 引入零开销强类型值类型 `readonly struct AssetKey`，并**强制默认**应用于框架全部资源与场景寻址契约，消除业务与框架边界处的裸 `string` 资源路径误传，同时保持底层对 YooAsset / Resources 的零转换开销与热更兼容性。

## 2. `AssetKey` 契约设计
位置：`Packages/com.liteframework.core/Runtime/Asset/Contracts/AssetKey.cs`（命名空间 `LiteFramework.Core.Asset`）

```csharp
public readonly struct AssetKey : IEquatable<AssetKey>, IComparable<AssetKey>
```
- **零开销存储**：内部仅持有单个 `private readonly string _value;` 字段。
- **构造与校验**：
  - `public AssetKey(string value)`：`string.IsNullOrWhiteSpace(value)` 时抛 `ArgumentException("资源键不能为空。", nameof(value))`。
  - `public static AssetKey From(string value) => new AssetKey(value);`
  - `public static AssetKey Empty => default;`
  - `public string Value => _value ?? string.Empty;`
  - `public bool IsValid => !string.IsNullOrWhiteSpace(_value);`
- **比较与哈希**：
  - `Equals(AssetKey)` / `==` / `!=` / `GetHashCode()` / `CompareTo(AssetKey)` 统一使用 `StringComparison.Ordinal` / `StringComparer.Ordinal`。
  - `ToString() => Value;`
- **强类型约束（严禁隐式转换）**：
  - **禁止提供 `implicit operator AssetKey(string)`**，强制调用方显式构造 `new AssetKey(...)` / `AssetKey.From(...)` 或复用业务常量表。
  - 可选提供 `public static explicit operator AssetKey(string value) => new AssetKey(value);`。

## 3. 全仓强制替换清单（资源/场景地址统一为 `AssetKey`）
1. **L0 Core (`com.liteframework.core`)**
   - `IAssetService`：`LoadAsync<T>(AssetKey key, ...)`、`TryLoadAsync<T>(AssetKey key, ...)`
   - `ISceneService`：`LoadSingleAsync(AssetKey key, ...)`、`LoadAdditiveAsync(AssetKey key, ...)`、`UnloadAdditiveAsync(AssetKey key, ...)`
2. **L0 Unity (`com.liteframework.unity`)**
   - `ResourcesAssetService`：接收 `AssetKey`，非法（`!key.IsValid`）抛 `ArgumentException`。
   - `UnitySceneService`：接收 `AssetKey`，非法（`!key.IsValid`）抛 `ArgumentException`。
3. **L1 Asset (`com.liteframework.asset.yooasset`)**
   - `YooAssetAssetService`：接收 `AssetKey`（内部 `SharedLoadCoordinator<(AssetKey Key, Type AssetType), AssetHandle>`）。
   - `YooAssetSceneService`：接收 `AssetKey`。
4. **L1 HotUpdate (`com.liteframework.hotupdate.hybridclr`)**
   - `HotUpdateOptions.ManifestKey` 改为 `AssetKey`（默认值 `new AssetKey(HotUpdateManifest.DefaultFileName)`）。
   - `HybridClrHotUpdateService` 加载清单与程序集时构造并使用 `AssetKey`。
5. **L1 Audio (`com.liteframework.audio`)**
   - `AudioCueDescriptor`：`AssetAddress` → `AssetKey AssetKey`（构造函数参数 `AssetKey assetKey`，校验 `IsValid`）。
   - `IAudioBackend.LoadClipAsync(AssetKey assetKey, CancellationToken ct)` 及 `UnityAudioBackend` 同步更新。
6. **L1 Config (`com.liteframework.config`) & Localization (`com.liteframework.localization`)**
   - `AssetLubanByteLoader` 与 `AssetLocalizationSource` 保留格式化模板 `string addressTemplate`，调用 `_assets.LoadAsync<TextAsset>(new AssetKey(address), ct)`。
7. **L1 Entity & VFX (`com.liteframework.entity`)**
   - `EntityDescriptor`：`EntityKey` 改为 `AssetKey`（校验 `IsValid`），`UnityEntityViewFactory` 同步更新。
   - `AssetPrefabPool`：`PrewarmAsync` / `SpawnAsync` / `Release` 的预制体地址全部改为 `AssetKey`（内部字典键 `(AssetKey Key, string Group)`）。
   - `VfxPlayRequest`：`Address` → `AssetKey AssetKey`，`UnityVfxService.PlayAsync` 校验 `request.AssetKey.IsValid`。
8. **L2 UI (`com.liteframework.ui`)**
   - `UiWindowDescriptor`：`AssetAddress` → `AssetKey AssetKey`（校验 `IsValid`），`UguiViewBackend` 同步更新。
9. **L3 GAS (`com.liteframework.gameplay.gas`)**
   - `GasCueBinding`：`VfxAddress` → `AssetKey VfxAssetKey`（`default` 表示不播特效；要求 `vfxAssetKey.IsValid || !string.IsNullOrWhiteSpace(audioCueId)`），`GasCueMediaBridge` 同步更新。
10. **Samples、测试与文档**
    - 在 `com.liteframework.core/Tests/Editor/AssetKeyTests.cs` 补充 `AssetKey` 完整单元测试。
    - 全量更新所有受影响包的 EditMode / PlayMode 测试、`Assets/Samples/MinimalApp`、`Assets/Samples/FrameworkShowcase` 以及 `Docs/API/` 中的代码示例。

## 4. 明确保持 `string` 的逻辑键（不混用 `AssetKey`）
- UI 窗口逻辑键 `UiWindowDescriptor.Key`、音频逻辑键 `AudioCueDescriptor.CueId` / `OpenCue` / `CloseCue` / `AudioCueId`、本地化文本键与语言码、VFS 相对路径、配置表名、Setting 键。
