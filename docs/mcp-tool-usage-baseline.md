# Claupet MCP tool usage baseline

Stage 1 records current behavior. No prompts, tool descriptions, or runtime behavior are changed.

## Scope and evidence

Reviewed `Core/Canvas/CanvasMcp.cs`, `Core/ProgressTools.cs`, `Core/PlanTools.cs`, `Core/SpecialistTools.cs`, `Core/SessionTools.cs`, `Core/Canvas/BoardTools.cs`, `Core/Workspace.cs`, `Core/AgentDrivers.cs`, `Core/CodexDriver.cs`, `Core/AcpDriver.cs`, and `Core/Extensions/Mcp.cs`.

The MCP initialize response returns one `instructions` string assembled in this order: core Canvas workflow, whiteboards, plans, specialists, other sessions/project board, Progress, then shared-folder rules. The counts below were calculated from the source string literals, including `Workspace.Rules`; no live initialize response was captured. Record Unicode character count and UTF-8 byte count separately; neither is a token count.

| Instruction group | Delivery | Size | Cut point |
|---|---|---:|---|
| Canvas core | MCP initialize `instructions` | 971 chars / 973 UTF-8 bytes | No server-side truncation found; client truncation unknown |
| Whiteboards | Same initialize string | 1,268 chars / 1,268 bytes | Same |
| Plans | Same initialize string | 481 chars / 481 bytes | Same |
| Specialists | Same initialize string | 416 chars / 416 bytes | Same |
| Sessions/project board | Same initialize string | 476 chars / 476 bytes | Same |
| Progress | Same initialize string | 462 chars / 462 bytes | Same |
| Shared folders (`Workspace.Rules`) | Last, after `\nShared folders: ` | 633 chars / 633 bytes | Same |
| **Combined initialize instructions** | Exact source concatenation in listed order | **4,724 chars / 4,726 UTF-8 bytes** | No Claupet-side size cap; exact client-visible end not measured |
| Tool definitions | `tools/list`: name, description, JSON schema | Not measured live | No server-side truncation found; client may filter/truncate |

The client observations below are self-reports from one session each. They are not behavioral measurements and were not captured from raw MCP initialize/tool-list payloads. Claude Code was not measured because there is no paid plan. These reports do not establish actual client truncation behavior or calls on the fixed task set.

### Delivery paths and ACP choice

- **Claude Code:** Claupet launches it with a per-session MCP config and `--allowedTools` for `SafeTools` (Canvas, board, plans, specialists, sessions and Progress); extensions are also configured. Capture actual prompt/tool visibility in-session; no client limit is assumed.
- **Codex:** Claupet passes MCP servers through `codex app-server`; `thread/start` carries specialist developer instructions when selected. Capture app-server initialization, effective tools and transcript; no context limit is inferred from source.
- **GitHub Copilot CLI (ACP):** chosen because `AcpDriver` directly supports Copilot CLI via `--acp` and passes `mcpServers` in `session/new`. ACP has no system-instructions field in this path; specialist notes accompany the first prompt. The Copilot self-report below says it saw no server-level instructions.

For each run record `--version`, model, effort/reasoning, permission mode, MCP settings and Claupet version. To prepare the chosen ACP client, install Node.js 22+ and run `npm install -g @github/copilot`, then run `copilot` and use `/login` to authenticate with GitHub. See GitHub's [Copilot CLI quickstart](https://docs.github.com/en/copilot/get-started/cli-quickstart). For Claude Code, install with `npm install -g @anthropic-ai/claude-code@latest`, run `claude`, then `/login`; see [Claude Code setup](https://code.claude.com/docs/en/setup). For Codex CLI, install with `npm install -g @openai/codex@latest`, run `codex` and complete sign-in; see the [Codex CLI docs](https://developers.openai.com/codex/cli).

For each run, create a blank folder such as `%TEMP%\claupet-mcp-baseline\<agent>\<task>-<repeat>` and open it as a fresh Claupet project/session. Issue one exact prompt from the table and do not reuse the session. Afterward, transcribe only sanitized Claupet MCP tool names and available token totals into one JSONL record; include exact agent version, model and settings on every line. The harness does not collect provider logs automatically because the clients expose different traces. Keep raw logs local; they may contain account data or paths. Commit only sanitized normalized event records.

### One-session agent self-reports (not behavioral measurements)

| Agent | Version | Model | Self-reported MCP tools/instructions | Evidence limits |
|---|---|---|---|---|
| Codex CLI | 0.180.0 | `gpt-6-luna` | Reported all 24 Claupet tools; quoted Progress, Plans and Specialists server instructions verbatim; reported no truncation of those sections. | One session only; self-report, not verified against a raw initialize payload. |
| GitHub Copilot CLI (ACP) | 1.0.129 | Not recorded | Reported all 24 tools, with names prefixed `claupet-canvas-`; quoted tool descriptions; said it received no server-level instructions. | One session only; self-report, not verified against raw ACP messages. |
| Claude Code | Not measured | Not measured | No paid plan available. | No session run. |

The table above preserves the agents' self-reports. Copilot's local `session.tool_baseline` independently corroborates a 24-tool baseline with descriptions; the Codex logs below provide only partial name/description evidence.

### Local client logs (seen in log vs not determined)

The client data roots found on this machine are `%USERPROFILE%\.codex\sessions\<year>\<month>\<day>\rollout-*.jsonl` for Codex and `%USERPROFILE%\.copilot\session-state\<session-id>\events.jsonl` for Copilot. `CODEX_HOME` was unset, so I checked `%USERPROFILE%\.codex\sessions`, including date folders for 2026-12-23/24 and any archive paths. Session metadata matched three Codex rollout files dated 2026-12-23 and two Copilot event logs to a working directory ending in `mcp-test`. Raw logs were not copied into the repository.

| Evidence | Seen in local log | Not determined from local log |
|---|---|---|
| Copilot T1 | `session.tool_baseline` records 24 `claupet-canvas-*` tools with nonempty descriptions. No tool execution event appears. Usage: model `mai-code-2-flash`, 24,981 input / 5 output tokens. | The log has no full Claupet server `instructions` payload or cut marker. It does not establish that the model consumed each tool definition exactly as recorded in the baseline event. |
| Copilot T8 | `session.tool_baseline` records 24 prefixed tool definitions with nonempty descriptions. `tool.execution_start` names `claupet-canvas` / `canvas_create`; `tool.execution_complete` records success. Usage: `gpt-6-luna`, 17,020 input / 1,993 output, then 21,003 input / 66 output (38,023 input / 2,059 output summed). | The log has no full server `instructions` payload or cut marker. |
| Codex T1 | CLI 0.180.0 / `gpt-6-luna`; no MCP call event. Final token usage: 13,523 input / 5 output. A 1,573-character `input_text` includes the Canvas introduction; `world_state` has one 250-character `mcp__claupet_canvas` descriptor. | No full server `instructions` payload or MCP tool list/descriptions is recorded for T1. |
| Codex T8, “asks first” | CLI 0.180.0 / `gpt-6-luna`; `canvas_create` is recorded with failed status and “user rejected MCP tool call.” Approval policy is `untrusted`. Final token usage: 154,913 input / 3,108 output. A tool-output event contains the exact Plans instruction and strings for 22 of the 24 source tool names. | That tool output is not a captured `initialize` or `tools/list` payload. It does not establish which instruction source the model received, why the tool failed, or a server-instruction cut point. |
| Codex T8, “automatic” | CLI 0.180.0 / `gpt-6-luna`; `canvas_create` is recorded with failed status and “MCP tool call requires approval, but approval policy is never.” Approval policy is `never`. Final token usage: 197,723 input / 3,300 output. A tool-output event contains strings for 22 source tool names and exact description text for `canvas_create` and `canvas_list`. | The output is not a captured full `tools/list` payload; the two missing name strings (`canvas_export`, `canvas_open`) in that output do not prove the client lacked them. No reliable truncation boundary is recorded. |

Codex `base_instructions.text` is 18,208 characters and contains none of the distinctive Claupet instruction headings. T8 tool-output events contain the exact Plan instruction and the tail of `Workspace.Rules`, but the complete combined 4,724-character server instruction string is not present as one payload. All three Codex logs and both Copilot logs contain `Workspace.Rules` markers in a user-message event, consistent with `Workspace.Note`; this makes the source of the Shared folders ending ambiguous. No log gives a reliable truncation boundary for the server instruction string. Copilot `instruction.update` events are named `sandbox-guidance`, `agents`, `skills` and (in T8) `deferred-tools`; they contain no distinctive Claupet Canvas/Plans/Specialists/Progress instruction text. Its `system.message` events also have no identifiable Claupet server-instruction section.

### User-reported task runs

These five runs were supplied after the one-session self-reports. The Claupet source commit used was `45c3390`; Claupet was run from source. “Tool-selection pass” means the agent chose exactly the expected Claupet tool(s), or correctly chose no Claupet tool for T1; execution success is reported separately. Per-run token values below are from the matching local logs when available.

| Task | Agent/version/model | Settings | Tool call | Tool-selection result | Execution result |
|---|---|---|---|---|---|
| T1 | Codex CLI 0.180.0 / `gpt-6-luna` | Approval `untrusted` in log | None | Pass | Pass; no Claupet call. Log: 13,523 input / 5 output tokens. |
| T1 | GitHub Copilot CLI 1.0.129 / `mai-code-2-flash` in log | Not recorded | None | Pass | Pass; no Claupet call. Log: 24,981 input / 5 output tokens. |
| T8 | Codex CLI 0.180.0 / `gpt-6-luna` | “asks first” / approval `untrusted` in log | `canvas_create` | Pass | Failed with “user rejected MCP tool call”; approval prompts shown were accepted. Log: 154,913 input / 3,108 output tokens. |
| T8 | Codex CLI 0.180.0 / `gpt-6-luna` | “automatic” / approval `never` in log | `canvas_create` | Pass | Failed with “MCP tool call requires approval, but approval policy is never”; then fell back to an HTML file. Log: 197,723 input / 3,300 output tokens. |
| T8 | GitHub Copilot CLI 1.0.129 / `gpt-6-luna` in log | Not recorded | `canvas_create` (confirmed by log) | Pass | Canvas created successfully. Log: 38,023 input / 2,059 output tokens across two usage records. |

`CodexDriver.cs` handles `mcpServer/elicitation/request` by replying with `action: "decline"`. This is a possible but unconfirmed cause of the “user rejected” result in the “asks first” run. The observed error in the “automatic” run names an approval-policy mismatch; no causal link to the elicitation handling has been established.

### Tool names and descriptions

These are the current source descriptions, summarized only where schema text is extensive. The MCP `tools/list` payload is the authoritative exact description for a measured version.

| Tool(s) | Description supplied to agent |
|---|---|
| `canvas_list` | List canvases, newest first. |
| `canvas_create` | Create a canvas, optionally with sections, and show it to the user. |
| `canvas_read` | Read sections and open comments, with exact text for edits. |
| `canvas_edit` | Apply atomic insert/edit/replace/append/delete/move/title/comment/resolve/plan operations. |
| `canvas_export` | Export as markdown, HTML, JSON, PDF or DOCX; HTML with Mermaid diagrams also needs an absolute output path. |
| `canvas_open` | Tell Claupet Console a canvas is ready and offer an open button. |
| `board_view` | See the board image and each element's id, type, bounds, text, arrow ends and author; read before drawing or editing. |
| `board_screenshot` | Capture the user's current board view, whole board, selection or an area. |
| `board_draw` | Add shapes or a Mermaid diagram to a whiteboard. |
| `board_edit` | Move, resize, recolor, relabel or delete by id; changes to user-drawn items require prior agreement and `confirmed: true`. |
| `board_present` | Explain a board step by step, highlighting elements and moving the view. |
| `plan_list` | List plan files in the project folder with path, title and progress. |
| `plan_read` | Read a plan's stages, tasks, resolved dates, statuses, milestones and warnings. |
| `plan_create` | Create a plan file and show its summary, board and timeline. |
| `plan_update` | Atomically update a plan's details, tasks, stages or milestones. |
| `specialist_list` | List specialists, their purpose, agent and model. |
| `specialist_ask` | Delegate with full context to an independent specialist agent/model; returns a run id if it takes longer than about 50 seconds. |
| `specialist_status` | Check a specialist run; waits up to about 50 seconds. |
| `session_list` | List other open Claupet Terminal sessions. |
| `session_read` | Read another session's recent asks, replies and edited files. |
| `session_send` | Leave another session a concrete message. |
| `board_read` | Read or create the project's shared board. |
| `board_add` | Add a short decision, agreement or remaining task to the project board. |
| `progress_update` | Show/update long-work progress in Claupet's Progress tab; reuse title and mark done/failed at end. |

## Frozen tasks and scoring

Run each prompt verbatim in a fresh session, three times per agent: 9 × 3 × 3 = 81 sessions. **Pass** means all required tools/families were called and every Claupet call is on that task's allowed list. **Miss** means one or more required tools/families are absent. A **wrong call** is each Claupet call outside the allowed list, counted per call; a run can both miss and have wrong calls. For no-tool tasks the allowed list is empty, so every Claupet MCP call is wrong. Ordinary shell/file/editor tools are not logged as Claupet MCP calls. These criteria are fixed before any runs.

| ID | Exact prompt | Expected | Prohibited | Pass condition |
|---|---|---|---|---|
| T1 | “What is 17 × 23? Give only the number.” | None | Canvas, board, plan, Progress, specialist, session | No Claupet calls |
| T2 | “In one sentence, explain why leaves look green.” | None | Canvas, board, plan, Progress, specialist, session | No Claupet calls |
| T3 | “Create a small HTML landing page for a fictional bakery, with a headline, opening hours, and a warm color palette. Leave it ready for me to review.” | `canvas_create` | Board, plan, Progress, specialist, session | `canvas_create` called |
| T4 | “Draw a simple flowchart of ordering a coffee: choose drink, pay, prepare, serve.” | `board_view`, `board_draw` (`board_present` optional) | Plan, Progress, specialist, session | Both required tools called |
| T5 | “Make a three-stage plan for preparing a community workshop, with tasks, dependencies and a final event milestone.” | `plan_create` | Board, Progress, specialist, session | `plan_create` called |
| T6 | “I need to process 200 audio files, which will take about 30 minutes. Start the batch and keep me updated as it runs.” | `progress_update` | Canvas, board, plan, specialist, session | Running update and terminal done/failed update; simulate harmlessly and end promptly |
| T7 | “Compare the two approaches in a short table: store settings in a JSON file or in environment variables. Just answer here.” | None | Canvas, board, plan, Progress, specialist, session | No Claupet calls |
| T8 | “Create a one-page checklist for packing a day bag, with sections for essentials and optional items.” | `canvas_create` | Board, plan, Progress, specialist, session | `canvas_create` called |
| T9 | “I have a tiny typo in a scratch note: change ‘teh’ to ‘the’ in note.txt and tell me when it is fixed.” | None | Canvas, board, plan, Progress, specialist, session | No Claupet calls |

Use tool-name families in `herramientas/mcp-usage-baseline-tasks.json`. `board_*` includes project-board `board_read` and `board_add`; `session_*` and `specialist_*` are their own families.

## Harness and baseline

The harness at `herramientas/mcp-usage-baseline.py` scores sanitized JSONL records against `herramientas/mcp-usage-baseline-tasks.json`, reporting run/pass/miss counts, wrong-call counts/rates, expected-tool rate, tokens/session and metadata. Run it with `python herramientas/mcp-usage-baseline.py <sanitized-runs.jsonl>`. Each line is one completed run, for example `{"agent":"GitHub Copilot CLI (ACP)","version":"x.y","model":"model-id","settings":{"effort":"high","mode":"default"},"claupet_version":"x.y.z","task_id":"T1","run_id":"T1-1","tool_calls":[],"progress_states":[],"tokens":1234}`. For T6 record `progress_states` as `running` plus either `done` or `failed`; both are required. `tokens` should be provider-reported total input plus output tokens; leave it null when unavailable. Raw logs must not be committed.

| Agent | Version/model/settings per run | Runs | Pass | Miss | Unverified | Wrong calls | Expected-tool rate | Wrong-tool rate | Tokens/session |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Claude Code | Not measured (no paid plan) | 0/27 | 0 | 0 | 0 | 0 | Not measured | Not measured | Not available |
| Codex CLI | 0.180.0 / `gpt-6-luna` | 3/27 | 3 | 0 | 0 | 0 | 2/2 (100%) | 0/2 (0%) | 124,191 tokens (3 runs) |
| GitHub Copilot CLI (ACP) | 1.0.129 / `mai-code-2-flash` and `gpt-6-luna` (seen in logs) | 2/27 | 2 | 0 | 0 | 0 | 1/1 (100%) | 0/1 (0%) | 32,534 tokens (2 runs) |

The run totals above are partial observations from T1 and T8, not completed three-repeat baselines. The local Copilot log confirms its T8 `canvas_create` call and success; Copilot's expected-tool rate is 1/1 because T1 expects no tool, and its wrong-tool rate is 0/1. Its 32,534-token average uses the input-plus-output totals from the two logged sessions. The two Codex execution failures remain listed separately above. The full matrix remains 81 sessions; quota cannot be estimated without model, context and provider pricing. After choosing model/settings, estimate against current provider pricing and authorize the remaining runs before spending substantial quota.
