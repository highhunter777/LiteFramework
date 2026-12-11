# LiteFramework

LiteFramework is a Unity 2022.3 UPM workspace for a small, composable application foundation.

## Package matrix

- **L0** `com.liteframework.core` is pure C# with domain folders directly under `Runtime/`. Domain contracts live in each domain's `Contracts/` folder, and stateless helpers live in `Runtime/Utils/`. `com.liteframework.unity` is the Unity host, depends only on Core and Unity built-ins, and contains the Editor validator.
- **L1** contains infrastructure and platform adapters such as UniTask, YooAsset, Input System, Newtonsoft, Luban, HybridCLR, audio, localization, VFX, and WeChat integrations.
- **L2** contains optional architecture families such as UI and networking. Implementations depend on contracts in the lower layers.
- **L3** contains gameplay capabilities and learning outcomes that graduate from the incubation area.

The dependency direction is `Core → Unity → peer capability packages → business Apps`. Core has no engine or package references. Runtime framework code belongs in `Packages/`, while `Assets/Samples/` holds verification samples and `Assets/Labs/` holds experiments.

Core asynchronous APIs use BCL `Task` and `ValueTask` with `CancellationToken`. No framework-specific `LiteTask` wrapper is introduced.

New work starts under `Assets/Labs/<Topic>`. It may graduate to a package after it has a pure-C# core or clear contract, passes the architecture validator, has focused tests, and includes a minimal sample.

Run `LiteFramework > Architecture > Validate Packages` in the Unity Editor to validate package structure, dependency direction, cycles, and asset isolation.

