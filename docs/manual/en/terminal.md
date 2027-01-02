# ⌨️ Claupet Terminal

**English** · [Español](../es/terminal.md)

*New in 2.5.0.* Work with your agents in blocks instead of on a terminal screen: your prompt, what it's
thinking, each step with its change, permissions and the end of the turn, all in view.

**On this page:** [What it is](#what-it-is) · [Open a session](#how-to-open-a-session) ·
[The blocks](#the-blocks) · [Permissions and questions](#permissions-and-questions) ·
[Change model, effort and permissions](#how-to-change-the-model-effort-or-permissions-mid-session) ·
[Other agents](#codex-gemini-cli-copilot-cli-and-opencode) · [Shells](#shells-in-blocks) ·
[Projects](#projects) · [Branches, Changes and Processes](#the-branches-changes-and-processes-panel) ·
[Settings › Terminal](#settings--terminal) · [Limits](#limits)

## What it is

Claupet Terminal is a view in [Claupet Console](console.md) (the **Terminal** button on the rail). It opens
coding agents and shells in tabs and shows each thing in its own block:

- **Claude Code**, **Codex**, **Gemini CLI**, **Copilot CLI** and **OpenCode**: whichever are installed on your computer.
- **Shells**: PowerShell, Git Bash and WSL bash on Windows; bash, zsh and PowerShell 7 (if installed) on Linux
  and macOS. Each command with its output, and full-screen programs (vim, less, claude) across the whole session.
- **Several sessions at once**, grouped by project, each with its own account, model, effort and
  permissions.

<p align="center">
  <img src="../../capturas/manual/terminal-sesion.png" alt="A Claude Code session in blocks in Claupet Terminal" width="720">
</p>

## How to open a tab

1. In Claupet Console, press **Terminal** on the rail.
2. Press **+** (**New tab**), above the list, or **Ctrl+T**. A small menu opens:

   | Part | What it sets |
   |---|---|
   | **Project** | At the top: where it opens. Tap **Change** to choose another: linked projects, recent ones, **Browse for a folder…** or **Browse for a file in the project…** (opens the root of its git repository or, without one, its folder). |
   | **Open with** | Claude Code, another installed agent (Codex, Gemini CLI, Copilot CLI, OpenCode) or one of your computer's terminals. |
   | **Own worktree** | *(With an agent or a specialist, in a git repository)* The session starts in its own folder and branch, without touching the project's. **From** shows the branch it starts from: the last one chosen in that project or, the first time, the main branch; tap **Change** to choose another (local ones and those on `origin`). See [Session worktrees](#session-worktrees). |
   | **With the account** | *(Claude Code)* This tab's account; the green dot means it's signed in. |
   | **Model and effort** | *(Claude Code)* `haiku`, `sonnet`, `opus`, `fable` or "default", with the version each one points to, and the effort: low, medium, high, very high or max. If a model is newer than its alias (for example, Fable 5.2 while `fable` is still on 5.1), it shows up too. Claude Code provides the list: Claupet takes it from each session, so a new model appears on its own. Older models and `opusplan` are chosen inside the session. |

3. Press **Open** (or **Enter**). Tapping the item that's already selected also opens it.

Claupet remembers what you opened last, with its account, model and effort. Permissions start on **the
session's**, whatever you have set in Claude Code, and can be changed in the session.

Claude Code's **Permissions** modes:

| Mode | What it does |
|---|---|
| **the session's** | Uses whatever you have set in Claude Code (the default). |
| **asks first** | Asks for permission for whatever needs it. |
| **accepts edits** | Edits files without asking; for anything else, it asks. |
| **plans only** | Thinks and proposes a plan, without changing anything. |
| **automatic** | Decides on its own when to ask. |

> [!TIP]
> You can have several sessions open at once, each with a different account: for example, one with your
> personal account and another with your work one, in the same project.

### How to write to it

Type in the box at the bottom ("Write to Claude Code…"). **Enter** sends and **Shift+Enter** adds a new line.
While it's working, **Interrupt** (the two bars at the top, or **Esc**) stops the turn.

What you write while it works shows **Waiting**, and the agent reads it when it can. To have it read right away, send it
with **Ctrl+Enter**; with the box empty, **Ctrl+Enter** sends what was already waiting. Hovering over that message also
shows **Send now** and **Remove the message**. Claude Code, Codex and OpenCode go on with what they were doing. Gemini CLI
and Copilot CLI have to interrupt it, and so does Claude Code if it is waiting for a permission or an MCP tool: Claupet asks
first.

### How to rename a session

Press **F2**, or right-click the session › **Rename**. **Enter** saves and **Esc** leaves it as it was. If you leave it
empty, the automatic name comes back: the start of your first request. The name is kept when Claupet reopens and in the
history, and Claude Code and Codex store it too.

### The session bar

At the top of the session you see the folder, its branch and what's left to push, and how much of the context it
has used (a bar with its percentage; hovering also shows the account's 5-hour session usage).

### How to copy

- **Your prompt or a whole answer:** hover over the block and tap the **Copy** icon on the right.
- **Part of it:** select it with the mouse and press **Ctrl+C**, or right-click › **Copy** (**Select all**
  picks the whole block).

### Specialists and other sessions

> [!NOTE]
> **Experimental.** It works the same with Claude Code, Codex, Gemini CLI, Copilot CLI and OpenCode.

- **The tab's specialist.** In the box, next to the model, **specialist** picks which one this same session works as,
  without opening another: from the next message it follows its instructions, with the whole conversation and the tab's
  tools. With Claude Code, if the specialist has a model or effort, the session switches to them and goes back to the
  previous ones when you pick **No specialist**. The choice is kept when Claupet reopens.
- **A team of specialists.** In that same list you can check several: they are the tab's team. From the next request,
  each request goes to all of them at once, each in its own lane, and the session combines what they say. If the
  request mentions one with `@`, it goes only to that one. Unchecking down to one goes back to working as that one.
- **`@` calls a specialist.** Typing `@` shows your specialists; pick one with the arrows and **Enter** or **Tab**
  (**Esc** closes the list). `@pr-reviewer review PR 12` hands it that task, with what it needs from the conversation,
  and the agent tells you the result. With several (`@pr-reviewer @tester`), it starts them at once and combines their
  results. In Claude Code, your Claude Code specialists are subagents of the session: the
  work stays inside it, with no other tab. In the other agents, or with a specialist created after the tab opened, it is
  delegated separately. **Open separately**, in the list, opens it in its own tab. The agent can also call them on its
  own when a task matches a specialist's "when to use it".
- **Lanes.** What a subagent does shows under the **Delegated** step that started it: how many steps it has taken,
  whether it is thinking or writing and its last steps (**See all N steps** shows them all). It doesn't mix with the
  session's reply; several at once each get their own. Whatever it started in the background (a subagent or a command)
  keeps spinning in its step while it works, with how many tools it used and the last one; when done it shows its
  summary and, if you aren't looking at that tab, Claupet tells you what finished.
- **What separate specialists are doing** shows above the box: how it's going, its last steps and how long it's been;
  when done, its answer. **Open its session** opens its conversation in a tab; **Stop** stops it. Its permissions are
  answered in the island.
- **What's running, together.** Above the session, **N running** opens the list of what is working in any tab: sessions
  with their current step, their subagents, background tasks, terminal commands and separate specialists. A click takes
  you to its tab. With nothing running it doesn't show.
- **`#` brings another session's context.** Typing `#` shows the other tabs; `what did you decide about the token?
  #login-fix` adds what that session is about, its latest answers and what it edited.
- **Send to…**: hover over an answer and tap the arrow to send it to another tab. It waits above that tab's box ("Goes
  with your next message") and travels with what you write next; the **×** removes it.
- **Between agents.** A session can read what another is about and leave it a message. If the other one is idle, it
  gets it as a request ("Message from session…"); if it's working, when it finishes. After three messages in a row
  without you writing, the next ones don't go in on their own: they wait above the box for your next message.
- **The project board** is a canvas ("Pizarra · project name") every session of the project reads and where they note
  decisions and agreements, each note with who left it and when. Open it in **Canvas**.

## The blocks

| Block | What it shows |
|---|---|
| **Your prompt** | What you wrote, in bold with **›** in front. |
| **Thinking…** | While it thinks; when it's done, "Thought · 1,234 tokens". |
| **The answer** | The text, with code blocks set apart. |
| **A step** | What it did ("read", "edited", "created", "ran", "searched", "delegated"…) and on what, with lines added and removed (`+12 −3`). A click opens its diff or what it returned. A background command that prints its progress shows the percentage, the time left and a bar that moves on its own underneath. |
| **An MCP tool step** | The server with its icon (Canvas, Plans, Specialists, Progress, Contracts or the extension's name), what it does ("editing the canvas" while it works, "edited the canvas" when done), its data as tags and how long it took. A click shows all its data and what it returned; if it failed, the reason shows without opening it. Consecutive steps from the same server go together and, once they finish, fold into one line that opens with a click. |
| **The task list** | ☑ done, ◐ in progress, ☐ pending. |
| **A permission or a question** | Amber border until you answer. |
| **End of turn** | ✓ and how long it took, the turns and the cost if the agent reports them; or ✕ with the error. |

## Permissions and questions

<p align="center">
  <img src="../../capturas/manual/terminal-permiso.png" alt="A Claude Code permission in its block" width="720">
</p>

When the agent needs permission, its block says what it wants to do ("Wants to run", "Wants to edit"…), on
what, and the beginning of the command or text. Choose:

- **Allow**: just this once.
- **Always here**: always allows it in this project (shows up when the agent offers it).
- **Reject**.

<p align="center">
  <img src="../../capturas/manual/terminal-pregunta.png" alt="A Claude Code question with its options" width="720">
</p>

When it asks you something, the block shows each question ("Question 1 of 2") with its options and their
explanation. Pick one (or several, if it says "you can pick several"), or type your own in **Another
answer…**, and press **Answer**. With a single question that takes one choice, the click answers right away.
**Don't answer** declines it.

> [!TIP]
> **On the island too.** If the [island](isla.md) is on, the permission or question shows up there as well,
> so you can answer without going back to the Console. The first answer wins: the block then says "Allowed
> on the island" or "Answered on the island".

In the list on the left, a tab waiting for permission gets an amber dot.

## How to change the model, effort or permissions mid-session

In the box at the bottom, on the right (or below it, if the window is narrow), there are the account, the model
with its effort ("opus · high") and the permissions.

1. Tap the one you want to change.
2. Pick another value.
3. It applies from the next turn.

The account can't be changed in an open session: if you pick another one, a new tab opens with that account,
in the same folder and with the same model.

## Codex, Gemini CLI, Copilot CLI and OpenCode

If they're installed (and on the `PATH`), they show up in the new tab menu. They're shown in blocks just like
Claude Code, with their permissions here and on the island.

- The model, effort and permissions are chosen **inside the session**, in the box at the bottom, from what the
  agent reports when it opens.
- The tab's mark tells you what it is: **✻** Claude Code, **cx** Codex, **✦** Gemini CLI, **gh** Copilot CLI,
  **oc** OpenCode and **>_** a terminal.

### How to sign in to the other agents

Each agent has to be signed in. If it isn't, its session tells you, along with the command you need. Run it
once in any terminal and then type in the session again:

| Agent | What to run |
|---|---|
| **Gemini CLI** | `gemini` (and follow the steps to sign in) |
| **Copilot CLI** | `copilot login` |
| **OpenCode** | `opencode auth login` |
| **Codex** | `codex login`, or sign in to the Codex extension in your editor (VS Code, Cursor or Windsurf): if `codex` isn't on the PATH, Claupet uses the one that ships with that extension |

> [!NOTE]
> If an agent doesn't show up or says "… was not found. Is it installed and on the PATH?", install it and
> check that it opens when you type its name in a terminal.

## Shells in blocks

In the new tab menu, choose a terminal: Claupet offers the ones it finds on your computer.

| System | Terminals |
|---|---|
| **Windows 10 (1809) or newer** | PowerShell (7 if available; otherwise Windows PowerShell), Git Bash and WSL bash |
| **Linux and macOS** | zsh, bash and PowerShell 7 (if installed); your user's shell first |

zsh and bash load your usual files (`.zshrc`, `.zprofile`, `.bashrc` or `.bash_profile`); Claupet only adds
the block marks.

<p align="center">
  <img src="../../capturas/manual/terminal-shell.png" alt="PowerShell in blocks, each command with its output" width="720">
</p>

Each command stays in its own block, with its output, how it ended ("Finished fine (code 0)" or "Finished
with code 1") and how long it took.

| Key | What it does |
|---|---|
| **Enter** | Runs the command. |
| **↑** / **↓** | Go through previous commands. |
| **Ctrl+C** | Interrupts the one that's running (with nothing running, clears what you typed). |

- While a command is running, what you type goes to it (for example, to answer "Continue? [Y/N]").
  With the box empty, the arrows, **Tab**, **Enter** and **Esc** go straight to it: that's how you pick an
  option in a question, like `claude`'s trust prompt.
- Hovering over a block shows the **Copy** and **Repeat** icons.

### Full-screen programs

Programs that use the whole screen (`vim`, `nano`, `less`, the `git log` pager, `claude`, `htop`) fill the
session, with their colors and sized to the panel, like in any terminal. Keys, text, the mouse wheel and
**Ctrl+V** (paste) go straight to them. When the program exits, the blocks come back.
- A block shows the first 30 lines; **Show more lines** opens the rest. The last 400 are kept.

## Projects

The list on the left groups tabs by project (the folder). A project is linked automatically when you open a
session in its folder.

- **Expanded:** its branch and the state of the repository (for example, "↑2 · 3 uncommitted"), with its
  tabs below.
- **Collapsed:** how many tabs it has and a dot for each one.
- **Collapse all projects** / **Expand all projects**: the button at the top of the list.
- **The "⋯" menu** on each project: **New terminal here** (the default terminal), **Open an agent or another
  tab here…** (the new tab menu, in that folder), **Open the folder**, **Worktree setup…** and **Clean up
  worktrees…** (in a git repository; see [Session worktrees](#session-worktrees)) and **Unlink**.

> [!NOTE]
> Unlinking only removes the project from the list: it doesn't delete the folder. If it had open sessions,
> it closes them.

### Session worktrees

With **Own worktree**, each session works in a sibling folder of the project ("project-sesion-date") with its
own branch ("sesion/date"), which starts from the branch chosen in **From**, up to date with `origin`. That way
several sessions work at the same time without stepping on each other.

- **Local files.** git doesn't bring what isn't in the repository. When it creates the worktree, Claupet copies
  from the project folder, without overwriting anything or following links (symlinks or junctions):
  - Whatever the `.worktreeinclude` file at the root lists: one path per line (a file or a folder), relative to
    the root; lines starting with `#` are comments. Only what git ignores is copied. Wildcards (`*`, `?`), `!`,
    absolute paths and `..` aren't accepted. Limit: 2 GB and 50,000 files per worktree; anything that doesn't fit
    is reported in the session.
  - `.claude/settings.local.json`, if it exists and git ignores it.
  - Files marked with `git update-index --skip-worktree` (local values on top of a file in the repository): the
    local version is copied and they're marked the same way in the worktree, so they never show up as changes
    or go into a commit.
- **Setup.** In **⋯ › Worktree setup…** you write what runs in each new worktree before the agent opens (for
  example, installing dependencies). It runs with the default terminal and each line is a step:
  - In PowerShell (Windows PowerShell 5.1 too) it stops at the first line that raises an error or whose program
    ends with a code other than 0. Each step goes on a single line: a multi-line block (an `if` with its brace on
    another line) isn't supported.
  - In bash and zsh it runs with `set -e`: it stops at the first command that fails, except inside a pipeline,
    where only the last one counts.

  The tab opens right away and the agent starts when it's done; if it fails, you see the output and choose
  **Open the agent anyway** or **Close the tab**. Anything the setup leaves running in the background is stopped
  when it ends, and everything stops if you close the tab or the Console. It's saved on this computer, not in
  the repository, and has a 10-minute limit.
- **When you close the session,** if it left nothing behind (no changes or commits of its own), its folder and
  branch are deleted.
- **Clean up worktrees.** **⋯ › Clean up worktrees…** first shows what gets deleted and what stays, and why. Only
  worktrees Claupet created are offered, never the project's own, one on the main branch or one whose branch is
  the base of another. It deletes the ones with no changes or untracked files, whose branch is already fully in
  its source branch, with no session working there and no local files that would be lost: a file git ignores
  that is also in the project folder or listed in `.worktreeinclude`, or a skip-worktree file, whose content
  changed (identical copies don't count; whole ignored folders such as `bin`, `obj` or `node_modules` can be
  regenerated and don't count either). Each one is checked again right before it's deleted. Nothing is forced:
  if git won't delete a folder or a branch, it stays and you're told why.

Drag the edge of the list to widen it, and the button at the top switches it to **Icons only**. There:

- Each project starts with a chip with its initials in its own color (always the same for that folder); a click folds
  or unfolds it. When folded, the chip shows a dot if a session inside needs you or has finished.
- Each tab shows the first two letters of its request, with its agent's small seal. A freshly opened one shows the
  agent's mark; a terminal, `>_`; a specialist, its icon and color.
- **Amber with "!"**: waiting for your answer (a permission or a question). **A spinning ring**: working. **A dot**:
  finished and you haven't seen it (it goes away when you open it), or red if the last turn failed. **Dimmed**: closed.
- The open one has a soft background. Hovering shows its request, the project and branch, how it runs and its
  status.

## The Branches, Changes and Processes panel

The **Branches, changes and processes** button, at the top of the session, opens a panel on the right with
these tabs:

| Tab | What it shows |
|---|---|
| **Branches** | The repository's branches, which agent is working on each one, whether it has a worktree, what's left to commit and whether its remote is gone. Tap the current branch or one with a worktree to open a session there. |
| **Changes** | Uncommitted files with their added and removed lines. Tap one to see its diff. |
| **Processes** | What each session started, with its memory. **Stop** ends the process and whatever it started. Refreshes every 3 seconds. |
| **Progress** | How anything with a percentage is going, without asking the agent: Claupet downloads (local model, voices, extensions, update), background commands that print their progress (download bars, `45%`, `12/25`), what the agent reports with `progress_update` (with its stages) and what a script reports with `cpt progress`. Tap an item from another session to go to its tab. Refreshes every 2 seconds. |

> [!TIP]
> A script can report its progress with `cpt progress "<title>" <40 | 3/25 | done | failed> [detail]`. If an agent of the
> Terminal runs it, it shows up in that agent's session.

### Agent alerts

Ask an agent to watch something and tell you, for example: "check the network every 10 minutes and send me an urgent
alert if a new device shows up". The agent uses `alert_send` and Claupet shows a notice with the name of the session and
of the agent. There are three levels: **info** closes by itself, **warning** and **urgent** stay until you close them. Tap
the notice to go to that session. An alert only shows text: it doesn't approve permissions or run anything.

Each session can alert up to 5 times in 10 minutes, and another 5 with urgent ones. Repeated alerts are merged into one.

A script can alert too, without a model:

```sh
cpt alert "Disk almost full" "2 GB left" --level warning --key disk
cpt alert --key disk --resolved "Freed 40 GB"
```

<p align="center">
  <img src="../../capturas/manual/terminal-panel-ramas.png" alt="The panel's Branches tab" width="48%">
  <img src="../../capturas/manual/terminal-panel-cambios.png" alt="The panel's Changes tab, with a diff" width="48%">
</p>

> [!NOTE]
> Branches and Changes need the folder to be a git repository and git to be installed.

## Settings › Terminal

How sessions look and what they do when they sit idle. Open it from **Settings › Terminal** in the Console. It's saved on this computer and applies to every tab.

<p align="center">
  <img src="../../capturas/manual/terminal-ajustes.png" alt="The Terminal settings with their preview" width="720">
</p>

In four groups:

**Tabs**

| Option | Values |
|---|---|
| **Tab list** | With description or Icons only (also with the button at the top of the list). |
| **Default terminal** | The one **New terminal here** opens, in each project's menu. |

**Sessions**

| Option | Values |
|---|---|
| **Pause idle sessions** | On by default. Closes the agent of an unused tab to free memory; when you return to it, it resumes on its own, with its conversation and what you typed in the box. |
| **Pause after** | From 1 minute to 24 hours (30 minutes by default) without working, without being shown and with no one writing to it. |
| **Continue when the limit resets** | On by default. If a turn was cut off by the account's usage limit, it asks the agent to continue when the limit resets. |

**Appearance** (at the top, a preview that changes as you pick)

| Option | Values |
|---|---|
| **Font** | "The usual one" or an installed monospaced font (Cascadia Mono, Consolas, JetBrains Mono, Fira Code…). |
| **Size** | From 11.5 to 18 pt, with **−** and **+**. |
| **Line spacing** | Tight, Normal or Wide. |
| **Text color** | The theme's, Amber, Green or Ice. |
| **Terminal palette** | Claupet, Soft or Vivid: the 16 colors full-screen programs use. |
| **Cursor** | Block, Bar or Underline (for full-screen programs). |
| **Background** | The theme's, Darker or Black. |
| **Animations** | Full or None ("Thinking", loading, sending and fading in). Without them, it uses less. |
| **Ligatures** | Off, `->` and `!=` look as typed; on, as a single sign (if the font has them). |

**Linked projects**, each with its folder, how many tabs it has and **Unlink**. **Defaults**, at the top, goes
back to the original values.

## Limits

- **Closing Claupet Console closes every Terminal session**: no agent is left running. If a tab is still working (background tasks included), it asks first; the same goes for closing that tab or unlinking its project.
- **When Claupet Console opens again**, the tabs are paused. Resuming one continues the same conversation, with its model, effort and permissions, also with Codex, Gemini CLI, Copilot CLI and OpenCode: each of those agents keeps its own conversation, and it shows when you resume it. If the agent can't resume it, the tab says why and lets you try again or open a new one, with what you typed in the box.
- **If a session ends**, a strip above the box says so and offers to resume it (or open it again). What you typed is kept and isn't sent on its own.
- **An idle session pauses on its own** (if it's on in Settings › Terminal): Claude Code, Codex, Gemini CLI and OpenCode ones, once they finished their turn, aren't shown (another tab, another Console section or the window minimized) and left nothing running: an unanswered permission or question, background tasks (including subagents launched in the background, until their completion notice arrives), specialists, messages from other sessions waiting, scheduled tasks (CronCreate, including those of `/loop`), a `ScheduleWakeup` in its last turn or a `Monitor` not stopped. Scheduled work is recognized from the steps of the conversation: anything scheduled outside it isn't seen. If a task's completion notice never arrives, it stops holding the session after 6 hours with no news from it. With Codex, Gemini CLI and OpenCode, Claupet looks at the subagents and commands they report as still running and at the processes they opened since their first command: while one is left, they don't pause. Copilot CLI never pauses: it can leave subagents working and it isn't confirmed that it reports them. A session that serves a page open in the Browser doesn't pause either: if its agent, or a process it started (a development server), listens on the port of a local tab (`localhost`, `127.0.0.1`…), even with the panel closed. On macOS, if it can't read which process listens, no session that started other processes pauses while a local page is open. The list shows it as idle, not closed. It resumes when you see it again, or on its own if a message from another session or a request from Projects reaches it.
- **If a turn is cut off by the usage limit**, a strip above the box says when it resets: at that time the agent is asked to continue ("Continue where you left off."). It won't happen if you write to it first, press **Cancel** or the reset is 24 hours or more away. If there's unsent text in its box at that time, it isn't asked and the strip says so. It works with Claude Code and Codex, while the Console is open.
- The other agents need to be installed and signed in.

---

[← Claupet Console](console.md) · [Index](README.md) · [The pets →](mascotas.md)
