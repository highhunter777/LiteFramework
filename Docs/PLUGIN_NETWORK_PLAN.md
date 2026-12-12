# LiteFramework Batch 5（L2 联机家族：Contracts + 自研栈）设计方案

本批次落地 `com.liteframework.network.contracts` 与 `com.liteframework.network.custom` 两个纯 C# 联机包，完成**内存弱网仿真 + KCP 本地真实回环 + 会话心跳重连 + 质量探针 + AES-GCM 安全信封**全链路闭环。`com.liteframework.network.fishnet` 暂缓（当前无 FishNet 4 需求，后续引入 FishNet 4 后再按官方 API 全新适配）。

## 1. 架构硬约束
- `com.liteframework.network.contracts`：`noEngineReferences: true`，仅依赖 `com.liteframework.core`。
- `com.liteframework.network.custom`：`noEngineReferences: true`，仅依赖 `com.liteframework.core` 与 `com.liteframework.network.contracts`。
- 严禁耦合 `Test` 的业务层（`LiteSim`、`LiteProtocol`、`LiteSync`），严禁参考 `My3D-Network`，禁止全局单例与运行时反射扫描。
- 所有框架 `.cs` 文件使用简洁中文 XML 文档注释（`/// <summary>...</summary>` 紧贴类型声明或 `[Attribute]` 上方），零 `"中文注释"` 占位符，零英文 `// Responsibility:` 头部。
- EditMode 单测严禁 `async Task` 签名，统一使用同步 `void` 方法。

## 2. 包设计详情

### 2.1 `com.liteframework.network.contracts`（纯 C#，`noEngineReferences: true`）
- **基础枚举与值类型**：
  - `DeliveryMode`：`ReliableOrdered`、`Unreliable`。
  - `ConnectionState`：`Disconnected`、`Connecting`、`Connected`、`Reconnecting`。
  - `NetworkEndpoint`：`Host`、`Port` 值类型及基础校验。
  - `RemoteAddress`：IP 规范化工具（`IPv4-mapped IPv6` 统一归一为 IPv4，去掉端口）。
  - `NetworkQualitySnapshot`：`RttMs`（无样本为 `-1`）、`LossPermille`（0..1000，无样本为 `-1`）、`Connected`、`HasSample`。
- **传输层窄端口**：
  - `INetworkClientTransport : IDisposable`：`Connected`、`Connect(string host, int port)`、`Disconnect()`、`TickIncoming()`、`TickOutgoing()`、`Send(ArraySegment<byte> data, DeliveryMode mode)`、`OnConnected`、`OnData(ArraySegment<byte>, DeliveryMode)`、`OnDisconnected`、`OnError(string)`。
  - `INetworkServerTransport : IDisposable`：`BoundPort`、`Start(int port)`、`Stop()`、`TickIncoming()`、`TickOutgoing()`、`SendTo(int connectionId, ArraySegment<byte> data, DeliveryMode mode)`、`Broadcast(ArraySegment<byte> data, DeliveryMode mode)`、`Disconnect(int connectionId)`、`GetRemoteAddress(int connectionId)`、`OnConnected(int)`、`OnData(int, ArraySegment<byte>, DeliveryMode)`、`OnDisconnected(int)`。
- **会话、消息编解码与路由**：
  - `INetworkSession : IDisposable`：`State`、`StateChanged`、`MessageReceived`、`ConnectAsync(NetworkEndpoint, CancellationToken)`、`DisconnectAsync(CancellationToken)`、`Send(int messageId, ArraySegment<byte> payload, DeliveryMode mode)`、`Tick(float deltaTime)`。
  - `INetworkMessageCodec`：`Encode<T>(int messageId, T message)`、`Decode<T>(ArraySegment<byte> payload)`（可自由对接 Newtonsoft/Protobuf/MemoryPack）。
  - `INetworkDispatcher`：显式注册/注销消息处理器 `Register(int messageId, Action<ArraySegment<byte>> handler)`、`Register<T>(int messageId, INetworkMessageCodec codec, Action<T> handler)`、`Dispatch(int messageId, ArraySegment<byte> payload)`（零反射）。
  - `INetworkQualityMonitor`：`CurrentQuality`、`QualityUpdated`。

### 2.2 `com.liteframework.network.custom`（纯 C#，`noEngineReferences: true`）
- **内存弱网仿真对（`InMemoryNetworkPair` / `InMemoryClientTransport` / `InMemoryServerTransport`）**：
  - 支持注入单向/双向固定延迟、随机抖动（确定性种子）、丢包率、乱序与主动断链，供 EditMode 无 Socket 确定性联机单测使用。
- **KCP 传输实现**：
  - 复用 `Test/Packages/com.litegame.shared/Runtime/Net/Transport/Kcp/Vendor` 洁净 kcp2k 内核（置于 `Runtime/Transport/Kcp/Vendor/`），封装为实现 `INetworkClientTransport` / `INetworkServerTransport` 的 `KcpClientTransport` 与 `KcpServerTransport`，支持 `Start(0)` 系统分配端口 + `BoundPort` 回读。
- **消息帧与会话状态机**：
  - `NetworkPacketFramer`：紧凑二进制帧头（区分控制帧：心跳 Ping/Pong、质量探针、业务消息帧 `[FrameKind:1][MessageId:4][Payload]`）。
  - `NetworkDispatcher`：实现 `INetworkDispatcher`，显式路由表分发。
  - `CustomNetworkSession`：实现 `INetworkSession` 与 `INetworkQualityMonitor`，驱动传输层 `TickIncoming`/`TickOutgoing`，内置心跳保活、超时判离、指数退避自动重连与 RTT/丢包质量探针（`NetworkQualityProbe`）。
- **AES-GCM 安全信封装饰器**：
  - 参考 `Test/Packages/com.litegame.shared/Runtime/Net/Security` 洁净重构并适配新契约：`IAesGcmCipher`、`ManagedAesGcmCipher`、`SecureEnvelopeOptions`、`SecureEnvelopeClientTransport`、`SecureEnvelopeServerTransport`，可透明包裹 `InMemory*Transport` 或 `Kcp*Transport`，支持防重放序号窗口与密钥校验，篡改密文或非法序号自动丢弃并上报 `OnError`。

## 3. 验收门禁
1. `com.liteframework.network.contracts` 与 `com.liteframework.network.custom` 严格保持 `noEngineReferences: true`，`Validate Packages` 0 错误 0 警告。
2. EditMode 测试覆盖：
   - 内存回环仿真收发、显式 `NetworkDispatcher` 路由、延迟/丢包弱网注入；
   - 会话心跳保活、超时判离、断线自动退避重连与质量探针 RTT/丢包统计；
   - AES-GCM 安全信封加解密往返、篡改密文拦截与重放包拦截；
   - **真实 KCP 本地回环（`127.0.0.1` + `Start(0)` 动态端口）**：明文 KCP + 套上 AES-GCM 安全信封后的 KCP 连接、可靠/不可靠消息收发与优雅断开。
3. 全仓库 EditMode + PlayMode 测试全绿，中文 XML 注释扫描零违规。
