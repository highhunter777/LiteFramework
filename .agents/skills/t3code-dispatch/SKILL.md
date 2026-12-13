---
name: t3code-dispatch
description: 使用 t3code CLI（`t3` 命令）直接分发、追踪、续发其他 Agent 代理（如 Codex、Claude、Antigravity），不依赖 MCP。当用户要求“用 t3code 叫 codex/claude 去做某事”、“派发后台代理并行开发/审查/写文档”、或需要查看/继续已有 T3 线程时，加载本 skill。
---

# T3 Code CLI 多代理分发指南

**核心原则**：一律通过本地 `t3` CLI 编排与分发其他 Agent，**不走 t3code MCP**。命令行调用支持通过 stdin (`-`) 传入任意长度 UTF-8 提示词，支持 `--worktree` 隔离并行开发与 `--wait --json` 结构化回传。

## 1. 前置检查

```powershell
# 确认 t3 CLI 可用且本地服务运行中
t3 --version
t3 thread list --project <目标项目路径或ID> --json
```

若目标目录尚未在 T3 Code 注册为项目，先登记：

```powershell
t3 project add <项目根目录> --title "<项目名>"
```

## 2. 常用 Provider / Model / Option 对照

| 简称 | `--provider` | `--model` | 推理档位 `--option` |
|---|---|---|---|
| Codex 6.2 Sol | `codex` | `gpt-6.2-sol` | `reasoningEffort=low\|medium\|high\|xhigh\|max\|ultra` |
| Codex 6.2 Astra | `codex` | `gpt-6.2-astra` | `reasoningEffort=low\|medium\|high\|xhigh\|max\|ultra` |
| Claude Opus 5.5 | `claudeAgent` | `claude-opus-5-5` | `effort=low\|medium\|high\|xhigh\|max\|ultrathink` |
| Claude Sonnet 5.5 | `claudeAgent` | `claude-sonnet-5-5` | `effort=low\|medium\|high\|xhigh\|max\|ultrathink` |
| Gemini 4 Neon | `antigravity` | `gemini-4-neon` | `thought_level=low\|medium\|high\|xhigh` |

> `--option` 必须与 `--provider` 和 `--model` 同时传入，可重复传多个。

## 3. 分发新任务（推荐走便携脚本或 stdin）

### 方式 A：使用封装脚本（推荐，免去 Windows 引号与编码坑）

```powershell
python E:\AiInfra\scripts\t3_dispatch.py start E:\MyProject `
  --agent codex --model 6.2sol --effort high `
  --title "Generate API docs" `
  --prompt "目标目录：E:\MyProject。在 Docs/api/ 下编写 API 文档并验证。"

# 长提示词可从文件读入（用完记得删除临时文件，或直接用 --prompt / 管道）
python E:\AiInfra\scripts\t3_dispatch.py start E:\MyProject `
  --agent codex --model 6.2sol --effort high `
  --title "Refactor auth" --worktree origin/main --branch feat/auth-refactor `
  --prompt-file <提示词文件路径>
```

### 方式 B：直接调用原生 `t3` CLI

```powershell
# 用 stdin ("-") 传入多行提示词，避免 PowerShell 转义问题
@'
目标目录：E:\MyProject
任务：补全模块 A 的边界测试并运行单测门禁。
约束：不修改无关模块；临时脚本用完立即删除。
'@ | t3 thread start E:\MyProject - `
  --title "Add module A tests" `
  --provider codex --model gpt-6.2-sol --option reasoningEffort=high `
  --json
```

常用附加参数：
- `--worktree <baseRef> --branch <newBranch>`：在独立 git worktree 中执行，适合多代理并行改码不互相踩工作区。
- `--wait`：阻塞等待该轮完成并打印回复（退出码 `1`=失败，`2`=等待用户回答问题）。
- `--output-schema <schema.json> --wait --json`：要求代理返回符合 JSON Schema 的结构化结果。

## 4. 查看进度、续发消息与列举线程

```powershell
# 查看线程状态与最近 5 条消息
t3 thread show <threadId> --messages 5 --json

# 向已有线程续发指令（忙碌时自动排队为下一轮，不打断当前执行）
"请补充运行 L1 门禁并汇报结果" | t3 thread send <threadId> - --json

# 列出某项目最近的线程
t3 thread list --project <项目路径或ID> --json
```

也可通过封装脚本执行：`t3_dispatch.py show <threadId>` / `send <threadId> --prompt "..."` / `list --project <path>`。

## 5. 派发提示词规范

每次分发代理时，提示词必须明确以下 4 项，避免代理越界或留垃圾：
1. **目录边界**：写明精确目标仓库/目录，多仓父项目（如 `E:\unityProject`）须明确禁止改动其他子目录。
2. **明确交付物**：列出要改/要建的文件范围与非目标（不碰什么）。
3. **验证命令**：给出必须跑通的编译/测试/文档门禁命令。
4. **洁净收尾**：明确要求禁止向正式代码写入里程碑/步骤/批次号等过程标记，所有临时文件与临时脚本用完即删。
