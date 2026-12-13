---
name: unity-asset-pipeline
description: Unity 序列化资产与工程操作的强制管线。只要任务涉及创建/修改场景(.unity)、Prefab、Material、ScriptableObject、AnimationClip、AnimatorController、Timeline、.meta 文件,移动/重命名/删除 Assets 下的文件,场景对象操作,Unity 工程设置,或批量导入外部资源,就必须先加载本 skill——这些内容禁直改文件,一律走 unity-pipeline CLI。
---

# Unity 资产操作管线

**为什么存在**：Unity 序列化资产（`.unity`/`.prefab`/`.mat`/`.asset`/`.controller`/`.anim`/`.meta`）携带 GUID 与序列化格式，文件系统直改会破坏引用、丢 `.meta`、产生不可合并的脏 diff。

## 判定表

| 操作 | 怎么做 |
|---|---|
| `.cs`、Shader、CSV、JSON、Markdown | 直接编辑（纯文本）；涉及多文件时先批量改完，再统一触发 Unity 刷新编译 |
| 创建/修改场景、Prefab、Material、ScriptableObject、AnimationClip、AnimatorController、Timeline | 必须走 `unity-pipeline` CLI（以当前实例 `unity command` 列表为准，不假定能力） |
| 移动/重命名/复制/删除 `Assets/` 下既有文件与文件夹 | 必须 Pipeline，禁文件系统工具（丢 `.meta`/GUID 关联） |
| 删除 `Packages/` 下既有 `.cs` 与其 `.meta` | `delete_asset` 仅接受 `Assets` 根；改用 `unity command eval_file` 执行 `UnityEditor.AssetDatabase.DeleteAsset("Packages/...")`，随后 `unity command recompile`（见下节） |
| 外部资源的 Unity 导入、导入设置与验证 | 必须 Pipeline；批量导入可先把源文件复制到目标目录 |
| 场景对象操作（GameObject 增删/层级/Transform/组件及序列化字段） | 必须 Pipeline |
| Unity 工程设置（Build Settings、Tags/Layers、Input、Quality、Graphics、Player Settings） | 必须 Pipeline |
| 手动创建/修改/删除 `.meta`、复用其中 GUID | 禁止 |
| 直改 `Library/`、`Temp/`、`Logs/`、`UserSettings/`、`*.csproj`、`*.sln` | 禁止 |
| 以字节方式改写二进制资产 | 禁止 |

## Packages 下删除

`delete_asset` / `move_asset` / `copy_asset` / `rename_asset` 的 authoring root 是 `Assets`，传 `Packages/...` 会被 400 拒收。用 `eval_file` 走 Unity 资产系统：

```bash
printf 'UnityEditor.AssetDatabase.DeleteAsset("Packages/com.example.pkg/Runtime/OldFile.cs");\n' > Temp/del.cs
unity command eval_file --file "Temp/del.cs"
# 用完立即删除 Temp/del.cs，再触发 unity command recompile
```

两个实测坑：
- `eval` / `eval_file` 的代码体是**语句块**，不是表达式。写 `return "ok";` 或裸表达式会报错，只放语句。
- 不要在 `eval` 里面调 `AssetDatabase.Refresh()`，它会阻塞超过 5s 主线程超时；刷新交给随后的 `unity command recompile`。

判据：`git status --porcelain` 里 `.cs` 与 `.meta` 成对出现为 `D`；全仓检索该 `.meta` 的 GUID 应 0 命中。

## 规则

1. 存在多个可连接的 Unity Editor 或开发版 Player 时，必须显式指定 `--instance` 或 `--project-path`。
2. Pipeline 不可达时：仅可编辑纯文本，不得修改序列化资源；未完成的必要验证必须明确说明。
3. 大范围重新导入、切换构建目标、构建 Player、批量改写资源——必须先获得明确授权。
4. 既有 UI Prefab 修改前须先读取现状，默认仅对点名节点与属性做最小增量改动，严禁重跑全量重建脚本或覆写未提及节点。
5. 一次性资产生成/迁移脚本集中放 `Editor/OneOff/`（顶部写用途/产出资产路径/退役条件），场景预览对象须标 `HideFlags.DontSave` 并在结束时销毁。
6. 临时脚本（如 `Temp/*.cs`、`AgentScripts/*`）用完必须立即删除；Scene/Prefab/Play Mode 结束后保存有意义修改、丢弃临时变更，不擅动用户未保存内容。
