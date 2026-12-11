# LiteFramework 本地化与配置表（Luban）插件设计方案

## 1. 设计目标与包分层

本批落地两大核心内容基础设施插件，遵循纯 C# 调度内核与 Unity/Vendor 适配分离原则：

1. **本地化插件族**：
   - `com.liteframework.localization.core`（**纯 C#，`noEngineReferences: true`**，仅依赖 `com.liteframework.core`）：负责 BCP-47 语言标签与多级回退链、按语言异步加载与原子切换、安全插值转义、可扩展复数规则、缺键策略与设置联动。
   - `com.liteframework.localization.unity`（依赖 `com.liteframework.core`、`com.liteframework.unity`、`com.liteframework.localization.core`）：负责通过 L0 `IAssetService` 加载 `TextAsset` 语言表、映射 `Application.systemLanguage` 到 BCP-47，以及在 TMP 存在时通过 `versionDefines` 提供 `LocalizedTmpText` 自动刷新组件。
2. **配置表插件族（Luban）**：
   - `com.code-philosophy.luban`（Vendor 嵌入包 `1.2.0`）：直接从 `Test\Packages\com.code-philosophy.luban` 迁移。
   - `com.liteframework.config.luban`（依赖 `com.liteframework.core`、`com.liteframework.unity`、`com.code-philosophy.luban`）：提供不绑死任何业务 `Tables` 类型的泛型原子加载容器 `LubanConfigContainer<TTables>`、双字节加载器（`AssetLubanByteLoader` + `FileLubanByteLoader`）以及确定性配置摘要 `DigestHex`。

## 2. 详细设计

### 2.1 `com.liteframework.localization.core`
- **程序集**：`LiteFramework.Localization.Core`（`noEngineReferences: true`，仅引用 `LiteFramework.Core`）
- **命名空间**：`LiteFramework.Localization.Core` / `LiteFramework.Localization.Core.Contracts`
- **核心类型**：
  - `LocaleCode`：BCP-47 解析、规范化与多级回退链生成（如 `zh-Hant-TW` → `zh-Hant` → `zh` → `sourceLocale`）。
  - `PluralCategory`（`Zero`、`One`、`Two`、`Few`、`Many`、`Other`）与 `IPluralRule` / `DefaultPluralRule`（默认英文 `n == 1 → One`，其余 `Other`；支持按语言前缀注册自定义规则）。
  - `MissingKeyBehavior`：`ShowKey`（返回 `[key]`）、`Placeholder`（返回 `"…"`）、`Empty`（返回 `""`）。
  - `LocaleChangedEvent`：可选发布的 L0 `IEventBus` 领域事件（携带 `PreviousLocale` 与 `CurrentLocale`）。
  - `LocalizationErrorCodes`：`SourceLoadFailed`、`KeyMissing`。
  - `ILocalizationSource`：`ValueTask<IReadOnlyDictionary<string, string>> LoadAsync(string locale, CancellationToken ct)`；内置 `MemoryLocalizationSource` 与 `JsonLocalizationSource`（支持平铺键值 JSON 解析，纯 C# 无外部依赖）。
  - `ILocalizationService` / `LocalizationService`：
    - `string CurrentLocale { get; }`、`string SourceLocale { get; }`、`int MissingKeyCount { get; }`
    - `event Action<string> LocaleChanged`
    - `ValueTask SetLocaleAsync(string locale, CancellationToken ct = default)`（同语言幂等；按回退链异步加载并合并；若加载失败则保留原语言与原词表不破坏现场）
    - `bool TryGet(string key, out string value)`
    - `string Get(string key)`（命中返回词条，缺键按 `MissingKeyBehavior` 返回并递增 `MissingKeyCount` + 写 `ILogger` 警告）
    - `string Format(string key, params object[] args)`（`{0}` 位置替换并对参数中的 `<` 转为全角 `＜` 防止 TMP 富文本注入）
    - `string FormatRaw(string key, params object[] args)`（允许可信参数保留富文本标签）
    - `string FormatPlural(string key, long count, params object[] args)`（优先匹配 `key.one` / `key.other` 等后缀，回退 `key.other` → `key`）
  - `LocalizationSettingsBinder`：桥接 L0 `ISettingService` 读写持久化语言键（默认 `"localization.locale"`）。

### 2.2 `com.liteframework.localization.unity`
- **程序集**：`LiteFramework.Localization.Unity`（引用 `LiteFramework.Core`、`LiteFramework.Unity`、`LiteFramework.Localization.Core`；通过 `versionDefines` 检测 `com.unity.textmeshpro` 定义 `LITEFRAMEWORK_TMP` 以按需启用 `LocalizedTmpText`）
- **核心类型**：
  - `AssetLocalizationSource`：按地址模板（如 `"Localization/{0}"`）通过 L0 `IAssetService.LoadAsync<TextAsset>` 加载 JSON 文本，读取后立即释放 `AssetLease<TextAsset>`；缺失文件返回空字典交由回退链处理。
  - `SystemLanguageMapper`：将 Unity `SystemLanguage` 映射为标准 BCP-47 标签（含 `ChineseSimplified → zh-CN`、`ChineseTraditional → zh-TW`、`English → en-US`、`Japanese → ja-JP`、`Korean → ko-KR` 等）。
  - `LocalizedTmpText`（`#if LITEFRAMEWORK_TMP`）：挂在 `TMP_Text` 上，序列化配置 `_key`，通过 `Bind(ILocalizationService)` 自动订阅 `LocaleChanged` 刷新文本，`OnDestroy`/`Unbind` 对称解绑。

### 2.3 `com.code-philosophy.luban` + `com.liteframework.config.luban`
- **Vendor 嵌入包 `Packages/com.code-philosophy.luban/`**：从 `E:\unityProject\Test\Packages\com.code-philosophy.luban` 完整迁移 `1.2.0`。
- **插件包 `Packages/com.liteframework.config.luban/`**：
  - `package.json`：dependencies 含 `com.liteframework.core`、`com.liteframework.unity`、`com.code-philosophy.luban`。
  - `Runtime/LiteFramework.Config.Luban.asmdef`：引用 `LiteFramework.Core`、`LiteFramework.Unity`、`Luban.Runtime`。
  - **核心类型**：
    - `ILubanByteLoader`：`ValueTask<byte[]> LoadTableBytesAsync(string tableName, CancellationToken ct)`。
    - `AssetLubanByteLoader`：按地址模板通过 L0 `IAssetService.LoadAsync<TextAsset>` 加载 `.bytes` 并复制 `byte[]` 后立即归还 `AssetLease<TextAsset>`。
    - `FileLubanByteLoader`：按磁盘目录直读 `{tableName}.bytes`，专供 EditMode 单测与离线工具使用。
    - `LubanConfigOptions`：`IReadOnlyList<string> TableNames`、`bool LoadConcurrently = true`。
    - `LubanConfigContainer<TTables>`（`IDisposable`）：
      - `bool IsLoaded { get; }`、`TTables Current { get; }`（未加载抛 `InvalidOperationException`）、`string DigestHex { get; }`（按表名 Ordinal 排序后对全表名+字节计算确定性 SHA-256 十六进制摘要）、`event Action<TTables> Reloaded`。
      - `ValueTask<TTables> LoadAsync(CancellationToken ct = default)` / `ValueTask<TTables> ReloadAsync(CancellationToken ct = default)`：
        1. 串行门控（`SemaphoreSlim`）防止并发重载竞态；
        2. 加载全部声明表的字节并计算候选 `DigestHex`；
        3. 通过用户注入的 `Func<Func<string, ByteBuf>, TTables>` 构造候选 `TTables`；
        4. 若提供可选校验器 `Func<TTables, string> validator` 且返回非空错误文本，抛出 `LiteException` 并**保持旧快照与旧摘要不受影响**；
        5. 校验通过后原子替换 `Current` 与 `DigestHex` 并触发 `Reloaded`。

## 3. `PackageArchitectureValidator` 边界规则

- `com.liteframework.localization.core`：运行时必须 `noEngineReferences: true`，仅允许依赖 `com.liteframework.core`。
- `com.liteframework.localization.unity`：仅允许依赖 `com.liteframework.core`、`com.liteframework.unity`、`com.liteframework.localization.core` 与 Unity/TMP 内置模块。
- `com.liteframework.config.luban`：仅允许依赖 `com.liteframework.core`、`com.liteframework.unity`、`com.code-philosophy.luban` 与 Unity 内置模块（程序集白名单含 `Luban.Runtime`）。
- L0（`core`、`unity`）禁止反向依赖 `com.liteframework.localization.*` 或 `com.liteframework.config.*`。

## 4. 验收标准

- Unity 编译 0 错误；EditMode 与 PlayMode 全量测试通过；`Validate Packages` 0 错误 0 警告。
- 所有框架 `.cs` 文件严格遵守中文 XML 文档注释规范。
