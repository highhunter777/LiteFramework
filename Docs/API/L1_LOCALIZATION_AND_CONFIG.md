# L1 本地化与配置表

本文对应本地已验收的三个包。`com.liteframework.localization.core` 提供纯 C# 本地化能力，`com.liteframework.localization.unity` 提供 Unity 资源与 TMP 适配，`com.liteframework.config.luban` 提供 Luban 字节表加载、校验及快照发布。Luban 运行时来自嵌入包 `com.code-philosophy.luban` 1.2.0。

## 包与程序集

| 包 | 运行时程序集 | 依赖 | 用途 |
| --- | --- | --- | --- |
| `com.liteframework.localization.core` | `LiteFramework.Localization.Core` | `com.liteframework.core` | BCP-47 语言码、词表来源、切换、格式化及复数规则 |
| `com.liteframework.localization.unity` | `LiteFramework.Localization.Unity` | Core、Unity 宿主、本地化 Core | 资源服务词表来源、系统语言映射及 TMP 文本绑定 |
| `com.liteframework.config.luban` | `LiteFramework.Config.Luban` | Core、Unity 宿主、`com.code-philosophy.luban` 1.2.0 | Luban 二进制配置表加载和原子热重载 |
| `com.code-philosophy.luban` | `Luban.Runtime` | 无 | Luban 的 `ByteBuf` 等运行时类型 |

`com.code-philosophy.luban` 是仓库内嵌 UPM 包，版本为 1.2.0。业务侧使用 Luban 工具链生成配置代码和 `.bytes` 表数据，使用生成的表加载入口构造表集合。`LubanConfigContainer<TTables>` 不负责生成配置代码或解析表结构，它为生成代码提供独立 `ByteBuf` 输入，并负责表集合校验、摘要和快照发布。

## 本地化 Core

公开类型位于 `LiteFramework.Localization.Core`，契约接口位于 `LiteFramework.Localization.Core.Contracts`。

| 类型 | 契约与行为 |
| --- | --- |
| `LocaleCode` | `Parse` 和 `TryParse` 规范化 BCP-47 标签；`GetFallbackChain(locale, sourceLocale)` 返回逐级回退链并确保包含源语言。 |
| `ILocalizationSource` | `ValueTask<IReadOnlyDictionary<string, string>> LoadAsync(string locale, CancellationToken ct)` 提供一个语言的词条表。 |
| `MemoryLocalizationSource` | 构造时复制传入词表并按规范化语言码保存。未提供的语言返回空表。 |
| `JsonLocalizationSource` | 接受 `Func<string, CancellationToken, ValueTask<string>>` 文本加载委托，解析平铺的 JSON 字符串对象。`Parse(string)` 可单独解析 JSON。 |
| `IPluralRule` | `PluralCategory Select(string locale, long count)` 选择 `Zero`、`One`、`Two`、`Few`、`Many` 或 `Other`。 |
| `DefaultPluralRule` | 默认仅 `count == 1` 选 `One`，其余选 `Other`。`Register(languagePrefix, rule)` 支持按最长语言前缀注册专用规则。 |
| `MissingKeyBehavior` | 缺失词条显示策略：`ShowKey` 显示 `[key]`，`Placeholder` 显示 `…`，`Empty` 返回空字符串。 |
| `LocaleChangedEvent` | `PreviousLocale` 与 `CurrentLocale` 组成的只读事件值；可经 Core 事件总线发布。 |
| `ILocalizationService` | 提供当前/源语言、缺失计数、`LocaleChanged` 事件、语言切换、查询及格式化。 |
| `LocalizationService` | 串行加载候选语言与源语言回退表，成功后一次发布语言和词表快照。格式化或加载失败不会发布不完整的新快照。 |
| `LocalizationSettingsBinder` | 将语言设置绑定到 `ISettingService`，可恢复保存的语言、记录成功切换并调用 `SaveAsync` 持久化。实现 `IDisposable`。 |

`LocalizationService.Format` 使用不变文化格式化参数，并将参数中的 `<` 替换为全角符号以避免参数插入富文本标签。需要插入可信富文本时使用 `FormatRaw`。`FormatPlural(key, count, args)` 首先查找 `key.<类别小写>`，再回退到 `key.other` 和 `key`，并将 `count` 作为格式参数 `{0}`，后续 `args` 从 `{1}` 起排列。

语言切换时按 `LocaleCode.GetFallbackChain` 的顺序合并词表，较具体语言的同名词条优先。加载异常会记录警告并保留已有语言快照。缺失词条计入 `MissingKeyCount` 并记录警告，`TryGet` 只查询而不增加计数。

## Unity 适配

| 类型 | 契约与行为 |
| --- | --- |
| `AssetLocalizationSource` | 接收 `IAssetService` 和可选地址模板 `Localization/{0}`。加载 `TextAsset` 后复制文本并释放资源租约，再由 `JsonLocalizationSource` 解析。缺失资源返回空词表以继续语言回退。 |
| `SystemLanguageMapper` | `Map(SystemLanguage language, string fallbackLocale = "en-US")` 将 Unity 系统语言映射为 BCP-47 标签。未列出的系统语言使用经 `LocaleCode.Parse` 校验的回退语言。 |
| `LocalizedTmpText` | 当包存在 `com.unity.textmeshpro` 时由 `LITEFRAMEWORK_TMP` 编译。组件需与 `TMP_Text` 同对象，调用 `Bind(ILocalizationService)` 后依词条键显示文本并订阅语言切换。修改 `Key` 会立即刷新，`Unbind` 取消订阅，销毁时自动取消订阅。 |

## Luban 配置表

| 类型 | 契约与行为 |
| --- | --- |
| `ILubanByteLoader` | `ValueTask<byte[]> LoadTableBytesAsync(string tableName, CancellationToken ct)` 按表名返回调用方持有的字节数组。 |
| `AssetLubanByteLoader` | 接收 `IAssetService` 和可选地址模板 `Config/{0}`，读取 `TextAsset.bytes` 并在返回前释放资源租约。 |
| `FileLubanByteLoader` | 接收配置目录，从 `<目录>/<表名>.bytes` 异步读取文件。适用于离线文件系统配置。 |
| `LubanConfigOptions` | `TableNames` 声明参与加载和摘要的表名，`LoadConcurrently` 控制表文件是否并行读取，默认 `true`。表名必须是单个安全相对文件名且不得重复。 |
| `LubanConfigContainer<TTables>` | 构造时接收加载器、选项、表工厂 `Func<Func<string, ByteBuf>, TTables>` 和可选校验委托 `Func<TTables, string>`。支持 `LoadAsync`、`ReloadAsync`、`Current`、`IsLoaded`、`DigestHex` 与 `Reloaded`。需释放容器。 |

容器串行化自身的加载和重载操作。每次候选加载先读取全部声明表，表工厂可按表名取得独立 `ByteBuf`，再运行校验委托。校验返回非空错误文本时抛出 `LiteException`，先前 `Current` 和 `DigestHex` 保持不变。通过校验后，在同一快照中发布表集合和 SHA-256 摘要，并触发 `Reloaded`。摘要按表名序和表名/内容长度计算，因此不受选项输入顺序影响。

## 接入示例

下面示例展示本地化切换、格式化、复数、TMP 绑定，以及以 Luban `ByteBuf` 读取入口构造表、校验和热重载。`GeneratedTables` 表示业务通过 Luban 生成的表集合类型，其构造器应从传入的读取委托读取已声明的表。示例内的 `ValidatedTableSet` 用于让配置容器部分可独立编译验证。

```csharp
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteFramework.Config.Luban;
using LiteFramework.Localization.Core;
using LiteFramework.Localization.Core.Contracts;
using LiteFramework.Localization.Unity;
using Luban;
using UnityEngine;

public static class LocalizationAndConfigExample
{
    public static async Task BindLocalizationAsync(
        ILocalizationService localization,
        LocalizedTmpText localizedText,
        CancellationToken ct)
    {
        localizedText.Key = "welcome";
        localizedText.Bind(localization);

        await localization.SetLocaleAsync("zh-Hant-TW", ct);
        string greeting = localization.Format("greeting", "玩家");
        string itemCount = localization.FormatPlural("inventory.items", 3);
        Debug.Log($"{greeting} {itemCount}");
    }

    public static async Task<LubanConfigContainer<ValidatedTableSet>> LoadAndReloadAsync(
        ILubanByteLoader loader,
        CancellationToken ct)
    {
        var container = new LubanConfigContainer<ValidatedTableSet>(
            loader,
            new LubanConfigOptions
            {
                TableNames = new[] { "item", "level" },
                LoadConcurrently = true
            },
            readTable => new ValidatedTableSet(
                readTable("item"),
                readTable("level")),
            tables => tables.ItemBuffer.Empty
                ? "item 表为空。"
                : null);

        await container.LoadAsync(ct);
        string firstDigest = container.DigestHex;

        // 更新配置文件后重新加载。校验失败时旧 Current 与摘要仍然有效。
        await container.ReloadAsync(ct);
        Debug.Log($"新配置摘要：{container.DigestHex}，上次摘要：{firstDigest}");
        return container;
    }

    public sealed class ValidatedTableSet
    {
        public ValidatedTableSet(ByteBuf itemBuffer, ByteBuf levelBuffer)
        {
            ItemBuffer = itemBuffer;
            LevelBuffer = levelBuffer;
        }

        public ByteBuf ItemBuffer { get; }
        public ByteBuf LevelBuffer { get; }
    }
}
```

实际接入生成表时，将示例中的 `ValidatedTableSet` 工厂替换为生成代码对应的构造入口，并在校验委托中检查跨表引用、必需行或业务约束。容器不会取得或释放业务生成表对象的所有权；业务负责在应用生命周期结束时释放容器。

使用资源服务时，可分别构造 `new AssetLocalizationSource(assetService)` 与 `new AssetLubanByteLoader(assetService)`。离线 Luban 文件则使用 `new FileLubanByteLoader(directory)`。设置持久化接入通过 `LocalizationSettingsBinder` 完成：构造时绑定服务与设置，启动时 `RestoreAsync`，设置变化后调用 `SaveAsync`，生命周期结束时释放 binder。
