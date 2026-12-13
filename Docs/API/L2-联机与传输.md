# L2 联机 API（Batch 5）

[返回 API 总览](README.md)

`com.liteframework.network` 只依赖 `com.liteframework.core`。两个运行时程序集均为纯 C#，并设置 `noEngineReferences: true`。业务 asmdef 按使用的 API 引用相应程序集。以下两个示例均使用 Contracts 和 Custom。

| 包内目录 | 程序集与命名空间 | 直接程序集引用 |
| --- | --- | --- |
| `Runtime/Contracts/` | [`LiteFramework.Network.Contracts`](../../Packages/com.liteframework.network/Runtime/Contracts/LiteFramework.Network.Contracts.asmdef) | `LiteFramework.Core` |
| `Runtime/Custom/` | [`LiteFramework.Network.Custom`](../../Packages/com.liteframework.network/Runtime/Custom/LiteFramework.Network.Custom.asmdef) | `LiteFramework.Core`、`LiteFramework.Network.Contracts` |

## 联机契约

| 类型 | API 与行为 |
| --- | --- |
| [`DeliveryMode`](../../Packages/com.liteframework.network/Runtime/Contracts/DeliveryMode.cs) | `ReliableOrdered` 表示可靠有序交付，`Unreliable` 允许丢包或乱序。 |
| [`ConnectionState`](../../Packages/com.liteframework.network/Runtime/Contracts/ConnectionState.cs) | `Disconnected`、`Connecting`、`Connected`、`Reconnecting` 分别表示未连接、首次连接中、已连接和自动重连中。 |
| [`NetworkEndpoint`](../../Packages/com.liteframework.network/Runtime/Contracts/NetworkEndpoint.cs) | `NetworkEndpoint(string host, int port)` 校验主机名或 IP 及 `1–65535` 的端口。公开 `Host`、`Port`，比较主机名时忽略大小写，`ToString()` 为 IPv6 地址加方括号。 |
| [`RemoteAddress`](../../Packages/com.liteframework.network/Runtime/Contracts/RemoteAddress.cs) | `Normalize(IPEndPoint)` 和 `Normalize(string)` 返回去除端口的 IP 文本，并将 IPv4 映射的 IPv6 转为 IPv4。空值与无法解析的地址返回空字符串。 |
| [`NetworkQualitySnapshot`](../../Packages/com.liteframework.network/Runtime/Contracts/NetworkQualitySnapshot.cs) | `NetworkQualitySnapshot(int rttMs, int lossPermille, bool connected)` 提供 `RttMs`、`LossPermille`、`Connected` 和 `HasSample`。丢包率以千分比表示，`1000` 代表 100%。缺失指标为 `-1`，任一指标可用时 `HasSample` 为真。 |
| [`INetworkClientTransport`](../../Packages/com.liteframework.network/Runtime/Contracts/INetworkClientTransport.cs) | `Connected`、`Connect(host, port)`、`Disconnect()`、`Send(data, mode)`、`TickIncoming()`、`TickOutgoing()`、`Dispose()`。提供 `OnConnected`、`OnData(data, mode)`、`OnDisconnected` 和 `OnError(string)`。 |
| [`INetworkServerTransport`](../../Packages/com.liteframework.network/Runtime/Contracts/INetworkServerTransport.cs) | `BoundPort`、`Start(port)`、`Stop()`、`TickIncoming()`、`TickOutgoing()`、`SendTo(connectionId, data, mode)`、`Broadcast(data, mode)`、`Disconnect(connectionId)`、`GetRemoteAddress(connectionId)` 和 `Dispose()`。连接、数据和断开事件均附带 `int connectionId`。内存和 KCP 服务端都支持 `Start(0)`，启动后从 `BoundPort` 读取实际端口。 |
| [`INetworkSession`](../../Packages/com.liteframework.network/Runtime/Contracts/INetworkSession.cs) | `State`、`ConnectAsync(NetworkEndpoint, CancellationToken)`、`DisconnectAsync(CancellationToken)`、`Send(messageId, payload, mode)`、`Tick(float deltaTime)` 和 `Dispose()`。`StateChanged` 通知状态变化，`MessageReceived(messageId, payload, mode)` 通知业务消息。取消令牌可省略。 |
| [`INetworkMessageCodec`](../../Packages/com.liteframework.network/Runtime/Contracts/INetworkMessageCodec.cs) | 应用实现 `ArraySegment<byte> Encode<T>(int messageId, T message)` 和 `T Decode<T>(ArraySegment<byte> payload)`，负责业务对象与负载的转换。发送时把编码结果传给 `session.Send`。 |
| [`INetworkDispatcher`](../../Packages/com.liteframework.network/Runtime/Contracts/INetworkDispatcher.cs) | `Register(int, Action<ArraySegment<byte>>)` 注册原始负载处理器，`Register<T>(int, INetworkMessageCodec, Action<T>)` 注册先解码再调用的处理器。`Unregister(int)` 返回是否移除，`Dispatch(int, ArraySegment<byte>)` 返回是否找到并调用处理器。 |
| [`INetworkQualityMonitor`](../../Packages/com.liteframework.network/Runtime/Contracts/INetworkQualityMonitor.cs) | `CurrentQuality` 读取当前快照，`QualityUpdated` 通知快照变化。 |

传输层由宿主逐帧调用 `TickIncoming()` 和 `TickOutgoing()`。客户端使用会话时只调用会话的 `Tick(deltaTime)`，单位为秒。接收回调中的 `ArraySegment<byte>` 按 `Offset` 和 `Count` 读取，需在回调返回前消费，跨帧使用时先复制。

## Custom 传输

### 内存弱网仿真

| 类型 | API 与行为 |
| --- | --- |
| [`InMemoryNetworkPair`](../../Packages/com.liteframework.network/Runtime/Custom/Transport/InMemory/InMemoryNetworkPair.cs) | `InMemoryNetworkPair(InMemoryNetworkOptions options = null)` 创建一对实现传输契约的 `Client` 和 `Server`。用 `AdvanceTime(TimeSpan)` 推进虚拟时钟，再驱动两端收包。`InjectDisconnect()` 断开当前连接并清空待交付数据。`Dispose()` 释放两端。 |
| [`InMemoryNetworkOptions`](../../Packages/com.liteframework.network/Runtime/Custom/Transport/InMemory/InMemoryNetworkOptions.cs) | `Seed` 默认为 `1`。`ClientToServer` 和 `ServerToClient` 分别配置单向 `Link`。构造时复制链路配置，固定种子与推进顺序可重现模拟结果。 |
| `InMemoryNetworkOptions.Link` | `Latency` 和 `Jitter` 影响两种交付模式。仅 `Unreliable` 受 `PacketLossRate` 与 `ReorderRate`（`0–1`）影响，命中乱序时追加 `ReorderDelay`（默认 `30 ms`）。其余参数默认值为零。 |

`Server.Start(0)` 使用虚拟端口。内存客户端在下一次 `TickIncoming()` 时推进连接并触发双方的连接通知。

### KCP 传输

| 类型 | API 与行为 |
| --- | --- |
| [`KcpClientTransport`](../../Packages/com.liteframework.network/Runtime/Custom/Transport/Kcp/KcpClientTransport.cs) | `KcpClientTransport(KcpTransportOptions options = null)` 实现客户端传输契约。开始连接后持续推进收发，由 `OnConnected` 通知连接就绪。 |
| [`KcpServerTransport`](../../Packages/com.liteframework.network/Runtime/Custom/Transport/Kcp/KcpServerTransport.cs) | `KcpServerTransport(KcpTransportOptions options = null)` 实现服务端传输契约。`Start(0)` 由操作系统分配 UDP 端口。`GetRemoteAddress` 返回规范化 IP，未知连接返回空字符串。另提供 `OnError(int connectionId, string error)`，绑定失败时连接编号为 `0`。 |
| [`KcpTransportOptions`](../../Packages/com.liteframework.network/Runtime/Custom/Transport/Kcp/KcpTransportOptions.cs) | 构造传输时读取配置。默认 `DualMode = true`、`Mtu = 1200`、`TimeoutMilliseconds = 10000`、`IntervalMilliseconds = 10`、`SendWindowSize = 32`、`ReceiveWindowSize = 128`、`FastResend = 2`。 |

`ReliableOrdered` 映射到 KCP 可靠通道，`Unreliable` 映射到不可靠通道。传给 KCP 的报文长度必须大于零，且受所选通道的上限约束。可靠通道的上限取决于 MTU 和接收窗口，不可靠通道的上限取决于 MTU。叠加会话帧或安全信封时，底层上限按封装后的长度校验。

## 客户端会话、分发与质量

| 类型 | API 与行为 |
| --- | --- |
| [`CustomNetworkSession`](../../Packages/com.liteframework.network/Runtime/Custom/Session/CustomNetworkSession.cs) | `CustomNetworkSession(INetworkClientTransport transport, CustomNetworkSessionOptions options = null, INetworkDispatcher dispatcher = null)` 实现会话和质量监视契约，额外提供 `OnError(string)`。构造后由会话持有并释放传输。 |
| [`CustomNetworkSessionOptions`](../../Packages/com.liteframework.network/Runtime/Custom/Session/CustomNetworkSessionOptions.cs) | 默认心跳 `HeartbeatInterval = 1 s`、空闲超时 `IdleTimeout = 5 s`、单次连接超时 `ConnectTimeout = 5 s`、探针间隔 `ProbeInterval = 1 s`、探针超时 `ProbeTimeout = 2 s`、探针窗口 `ProbeWindowSize = 32`。自动重连默认开启，初始退避 `InitialReconnectDelay = 250 ms`，上限 `MaxReconnectDelay = 8 s`。构造会话时校验并复制配置。 |
| [`NetworkDispatcher`](../../Packages/com.liteframework.network/Runtime/Custom/Session/NetworkDispatcher.cs) | 显式注册非负消息编号，每个编号对应一个处理器。重复注册抛出 `ArgumentException`，未注册编号分发返回 `false`。 |
| [`NetworkPacketFramer`](../../Packages/com.liteframework.network/Runtime/Custom/Session/NetworkPacketFramer.cs) | `WriteMessage(messageId, payload)` 生成业务帧。`TryRead(packet, out kind, out id, out payload)` 解析 `FrameKind`、编号与负载，无效帧返回 `false`。`TryCreateControlReply(packet, out reply)` 将 `Ping` 转为 `Pong`、`Probe` 转为 `ProbeReply`，其余输入返回 `false`。 |
| [`NetworkQualityProbe`](../../Packages/com.liteframework.network/Runtime/Custom/Session/NetworkQualityProbe.cs) | `NetworkQualityProbe(int windowSize = 32)` 用单调毫秒时刻处理 `RecordSent(sequence, nowMilliseconds)`、`RecordReply(sequence, nowMilliseconds)` 和 `Expire(nowMilliseconds, timeoutMilliseconds)`。未知或已处理的探针回复返回 `false`。`Snapshot(connected)` 汇总最近一次有效 RTT 和滚动窗口的探针丢包率，`Reset()` 清空采样。 |

发起 `ConnectAsync` 后保持帧更新，直到连接任务完成。等待连接时的取消请求由后续 `Tick` 处理。连接成功后可发送业务消息。收到业务帧时先调用已配置的分发器，再在会话仍已连接时触发 `MessageReceived`。

会话定期用 `Unreliable` 发送心跳与质量探针。服务端在 `OnData` 中通过 `TryCreateControlReply` 生成回复，保留收到的交付模式，并用 `TryRead` 识别业务帧。会话以最后收到的合法帧计算空闲时长。连接失败或空闲超时触发自动重连时，等待时间逐次翻倍直至上限，连通后重置退避。主动调用 `DisconnectAsync` 停止连接流程。

### 示例：内存弱网、心跳与消息分发

`RunAsync()` 以固定步长推进两端，在配置了抖动、丢包和乱序的链路上送达一条可靠业务消息，并返回心跳和探针已运行时的质量快照。

```csharp
using System;
using System.Threading.Tasks;
using LiteFramework.Network.Contracts;
using LiteFramework.Network.Custom;

public static class InMemoryNetworkExample
{
    public static async Task<NetworkQualitySnapshot> RunAsync()
    {
        const int echoMessageId = 24;
        using var pair = new InMemoryNetworkPair(new InMemoryNetworkOptions
        {
            Seed = 42,
            ClientToServer = new InMemoryNetworkOptions.Link
            {
                Latency = TimeSpan.FromMilliseconds(20),
                Jitter = TimeSpan.FromMilliseconds(5),
                PacketLossRate = 0.1,
                ReorderRate = 0.2
            },
            ServerToClient = new InMemoryNetworkOptions.Link
            {
                Latency = TimeSpan.FromMilliseconds(30),
                Jitter = TimeSpan.FromMilliseconds(5),
                PacketLossRate = 0.1
            }
        });
        var dispatcher = new NetworkDispatcher();
        using var session = new CustomNetworkSession(pair.Client, new CustomNetworkSessionOptions
        {
            HeartbeatInterval = TimeSpan.FromMilliseconds(50),
            IdleTimeout = TimeSpan.FromMilliseconds(500),
            ProbeInterval = TimeSpan.FromMilliseconds(60),
            ProbeTimeout = TimeSpan.FromMilliseconds(150),
            AutoReconnect = false
        }, dispatcher);

        int received = -1;
        dispatcher.Register(echoMessageId, payload => received = payload.Array[payload.Offset]);
        pair.Server.OnData += (id, packet, mode) =>
        {
            if (NetworkPacketFramer.TryCreateControlReply(packet, out var reply))
                pair.Server.SendTo(id, reply, mode);
            else if (NetworkPacketFramer.TryRead(packet, out var kind, out int messageId, out var payload)
                && kind == NetworkPacketFramer.FrameKind.Message && messageId == echoMessageId)
                pair.Server.SendTo(id, NetworkPacketFramer.WriteMessage(messageId, payload), mode);
        };

        pair.Server.Start(0);
        Task connecting = session.ConnectAsync(new NetworkEndpoint("localhost", pair.Server.BoundPort));
        Step();
        await connecting;

        session.Send(echoMessageId, new ArraySegment<byte>(new byte[] { 7 }), DeliveryMode.ReliableOrdered);
        for (int i = 0; i < 80; i++) Step();

        NetworkQualitySnapshot quality = session.CurrentQuality;
        if (received != 7 || !quality.Connected || quality.RttMs < 0)
            throw new InvalidOperationException("消息或质量采样未按预期送达。");

        await session.DisconnectAsync();
        return quality;

        void Step()
        {
            var step = TimeSpan.FromMilliseconds(10);
            pair.AdvanceTime(step);
            pair.Server.TickIncoming();
            session.Tick((float)step.TotalSeconds);
            pair.Server.TickOutgoing();
        }
    }
}
```

## AES-GCM 安全信封

| 类型 | API 与行为 |
| --- | --- |
| [`IAesGcmCipher`](../../Packages/com.liteframework.network/Runtime/Custom/Security/IAesGcmCipher.cs) | `Encrypt(nonce, plaintext, ciphertext, tag, associatedData)` 写入密文与认证标签。`TryDecrypt(nonce, ciphertext, tag, plaintext, associatedData)` 先验证标签，再写入明文，认证失败返回 `false`。使用 Span 参数，实现 `IDisposable`。 |
| [`ManagedAesGcmCipher`](../../Packages/com.liteframework.network/Runtime/Custom/Security/ManagedAesGcmCipher.cs) | `ManagedAesGcmCipher(byte[] key)` 是兼容 Unity Mono 的托管实现。密钥长度为 16、24 或 32 字节，nonce 为 12 字节，标签为 16 字节。直接调用时须保证同一密钥下每次加密的 nonce 唯一。 |
| [`SecureEnvelopeOptions`](../../Packages/com.liteframework.network/Runtime/Custom/Security/SecureEnvelopeOptions.cs) | `SecureEnvelopeOptions(byte[] key, int maxPayloadBytes = 64 * 1024, TimeSpan? handshakeTimeout = null)` 复制预共享密钥，默认明文上限为 64 KiB、握手时限为 5 秒。两端须配置相同密钥，发包还须满足底层传输的长度约束。 |
| [`SecureEnvelopeClientTransport`](../../Packages/com.liteframework.network/Runtime/Custom/Security/SecureEnvelopeClientTransport.cs) | `SecureEnvelopeClientTransport(INetworkClientTransport inner, SecureEnvelopeOptions options)` 实现客户端传输契约。安全握手成功后 `Connected` 为真并触发 `OnConnected`，接收事件提供解密后的负载。释放时一并释放底层传输。 |
| [`SecureEnvelopeServerTransport`](../../Packages/com.liteframework.network/Runtime/Custom/Security/SecureEnvelopeServerTransport.cs) | `SecureEnvelopeServerTransport(INetworkServerTransport inner, SecureEnvelopeOptions options)` 实现服务端传输契约。按连接完成认证后报告 `OnConnected`，`OnError(int, string)` 报告安全信封错误。释放时一并释放底层传输。 |

安全信封使用可靠有序通道进行预共享密钥认证握手，再使用按方向派生的密钥加解密业务数据。每个交付通道独立检查重复和超出窗口的序号。应用通过外层传输推进握手和收发。`HandshakeTimeout` 按实际经过时间计算，在 `TickIncoming()` 中检查。如果叠加 `CustomNetworkSession`，把外层客户端传输作为会话的构造参数。

### 示例：安全信封包裹 KCP 的本地回环

两端共用本次运行随机生成的密钥。服务端通过 `Start(0)` 申请 UDP 端口，客户端使用 `127.0.0.1` 连接。握手完成后发送一条可靠消息，服务端经安全信封回传，`RunAsync()` 返回解密后的文本。循环中异步让出执行，由两端继续推进实际时间下的收发。

```csharp
using System;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using LiteFramework.Network.Contracts;
using LiteFramework.Network.Custom;

public static class SecureKcpLoopbackExample
{
    public static async Task<string> RunAsync()
    {
        var key = new byte[32];
        using (var random = RandomNumberGenerator.Create()) random.GetBytes(key);
        var envelope = new SecureEnvelopeOptions(key);
        var kcp = new KcpTransportOptions { DualMode = false };
        var kcpServer = new KcpServerTransport(kcp);
        using var server = new SecureEnvelopeServerTransport(kcpServer, envelope);
        using var client = new SecureEnvelopeClientTransport(new KcpClientTransport(kcp), envelope);

        string error = null;
        bool serverAuthenticated = false;
        string echoed = null;
        kcpServer.OnError += (_, message) => error = message;
        server.OnError += (_, message) => error = message;
        client.OnError += message => error = message;
        server.OnConnected += _ => serverAuthenticated = true;
        server.OnData += (id, data, mode) => server.SendTo(id, data, mode);
        client.OnData += (data, _) => echoed = Encoding.UTF8.GetString(data.Array, data.Offset, data.Count);

        server.Start(0);
        client.Connect("127.0.0.1", server.BoundPort);
        await PumpUntilAsync(() => client.Connected && serverAuthenticated);

        const string message = "安全回环";
        client.Send(new ArraySegment<byte>(Encoding.UTF8.GetBytes(message)), DeliveryMode.ReliableOrdered);
        await PumpUntilAsync(() => echoed != null);

        if (echoed != message) throw new InvalidOperationException("回传内容不一致。");
        return echoed;

        async Task PumpUntilAsync(Func<bool> complete)
        {
            var clock = Stopwatch.StartNew();
            while (!complete())
            {
                if (clock.Elapsed >= TimeSpan.FromSeconds(6))
                    throw new TimeoutException("KCP 安全回环超时。");

                server.TickIncoming();
                client.TickIncoming();
                server.TickOutgoing();
                client.TickOutgoing();
                if (error != null) throw new InvalidOperationException(error);
                if (!complete()) await Task.Delay(2);
            }
        }
    }
}
```
