# ⚙️ Settings

**English** · [Español](../es/ajustes.md)

Every section of Settings and what each option does, in the order they appear.

**On this page:** [Where they are](#where-to-find-settings) · [General](#general) · [Alerts](#alerts) ·
[Appearance](#appearance) · [Pet](#pet) · [Assistant](#assistant) · [Answers](#answers) ·
[Extensions](#extensions) · [Island](#island) · [Accounts](#accounts) · [Consumption](#consumption) ·
[Terminal](#terminal)

## Where to find settings

| Place | How to open it | What's in it |
|---|---|---|
| **Quick settings** | The gear at the bottom of the icon's window, or **Settings…** in its menu. | The everyday ones, in five tabs: Alerts, Appearance, Assistant, Island and System. |
| **Claupet Console** | **Settings** on the rail, or **All settings › Open** at the bottom of quick settings. | Everything, in sections. At the top of the list, the **Search settings** field finds any option. |

<p align="center">
  <img src="../../capturas/manual/ajustes.png" alt="Claupet's settings in Claupet Console" width="720">
</p>

In the tables, 🪟 marks what's only in Claupet Console. Options your system doesn't have yet don't appear; a
section left empty says "Not available on this system yet."

**Search settings** is at the top of the section list in Claupet Console. Click the field, or press Ctrl+K inside
Settings: the search opens over the field, with the results below. Choosing one takes you to that option and
highlights it for a moment. Ctrl+Shift+K searches the whole Console.

## General

The language, how Claupet starts and its shortcuts.

| Option | What it does |
|---|---|
| **Language** | Español or English. Changing it restarts Claupet. It also changes the language of the microphone and the voice. |
| **Start with Windows** / **Start at login** | Opens Claupet when you turn on your computer. |
| **Shortcuts › In the Start menu** 🪟 | *Windows.* A shortcut that opens Claupet Console (on by default). |
| **Shortcuts › On the desktop** 🪟 | *Windows.* The same, on the desktop. |

### Hook and diagnostics

The permission hook and diagnostics.

| Option | What it does |
|---|---|
| **Permission notifications (hook) › Set up…** 🪟 | Opens the setup assistant. |
| **If something isn't working › Copy diagnostics** | Copies a summary, without emails or tokens, so you can ask for help. |
| **Remove hook and Windows startup › Remove…** 🪟 | Removes the Claude Code hooks and starting with the system. |

### Updates

New versions.

| Option | What it does |
|---|---|
| **Installed version** 🪟 | The version that's running. |
| **Check for updates** 🪟 | Once a day, on GitHub. Nothing is installed without asking you. |
| **Claupet X is available** | Shows up when there's a new version: **Download and install…**, the progress or **Restart now**. |
| **Keep Claude Code up to date** 🪟 | On by default. When Claupet opens and once a day, it updates Claude Code, so new models show up in the menus. Open sessions keep their version. If you turned off Claude Code's updates, you only get a notice and an **Update now** button. |
| **Keep Codex up to date** 🪟 | Off by default; shown if Codex is on the computer. Once a day, if it was installed with npm, it is updated when none of its sessions are open; otherwise you only get a notice. |

## Alerts

How Claupet lets you know when a session finishes or needs something.

| Option | What it does |
|---|---|
| **Notifications** | Shows notifications (see [Notifications and the island](isla.md#notifications)). |
| **Sound** | Notifications play a sound. |
| **Sound style** | Classic, Giggles, Chibi, Dokki, Gemma or Ciel. |
| **Show a sample notification** | Shows one, with its sound. |
| **Open sounds folder** | To put your own sounds in `propios`. |

## Appearance

The app's color and font, and your themes.

| Option | What it does |
|---|---|
| **Color** | Terracotta, Ocean, Forest, Lavender, Rose or Graphite. Picking one removes your own theme. |
| **Text › Font** 🪟 | The font of all of Claupet Console: any installed one, or **The theme's** (by default), which uses the theme's font. |
| **Text › Size** 🪟 | 90 %, 100 % (default), 110 % or 125 %. It enlarges the whole Console window, icons included, like a browser's zoom. |
| **Themes** 🪟 | The cards for your own themes. Tapping one selects it; its **⋯** menu exports or deletes it. |
| **New theme** 🪟 | Describe a theme and press **Create**: your agent designs it. |
| **Agent** 🪟 | Who designs it: Claude Code, Codex, Copilot CLI, Gemini CLI or OpenCode, among the installed ones. **Automatic** uses yours and, if it isn't signed in, the next one. |
| **Model** 🪟 | One of those that agent offers, or the one that matches the quality. |
| **Quality** 🪟 | Fast, Medium or High; with Claude, Sonnet, Opus or Fable. If the account doesn't have that model, it uses the next one. |
| **Import a theme** 🪟 | Brings in an exported theme (`.json`). |

The Terminal's code font stays in **Settings › Terminal**. More details in
[The pets](mascotas.md#colors-and-themes).

## Pet

What the pet looks like and does on the desktop. Rows from **Desktop pet** down appear when that option is on.
In quick settings, **Pet** and **Pet size** are still in the Appearance tab.

| Option | What it does |
|---|---|
| **Pet** | Classic, Chibi, Dokki, Gemma or Ciel; or just a refresh animation: Asterisk, Dots or None. |
| **Pet size** | Small, Medium, Normal or Large. |
| **Desktop pet** | The pet lives on top of your windows. |
| **On every desktop** 🪟 | Follows you when you switch virtual desktops (Spaces on macOS). |
| **Flow gestures (what the session is doing)** 🪟 | Shows each step: reading, searching, typing, building. Off, it dances while working. |
| **Dance to music** 🪟 | *Windows.* Bobs its head and dances when something is playing. |
| **Notification gesture** 🪟 | Repeats each notification's gesture. |
| **Wave when appearing** 🪟 | Waves when it appears. |
| **Get angry at too many clicks** 🪟 | Pouts, crosses its arms and fumes after lots of clicks. |
| **Sleep with no sessions** 🪟 | Sleeps when there are no sessions. |
| **Talk (notifications in a bubble)** 🪟 | Tells you each notification its own way. |
| **Other agents › One pet per agent** 🪟 | A pet for Codex, Gemini or Copilot, next to Claude Code's. |
| **…'s pet** 🪟 | Each agent's character. |

## Assistant

The chat with the pet, the answers, the voice and the keys.

| Option | What it does |
|---|---|
| **Chat with the pet** | A click on the pet opens its bubble to chat. |
| **Pet model** | Who answers in the bubble: Automatic, "Same as your sessions", Haiku (default), Sonnet, Opus, Fable or the local model. |
| **Answering account** 🪟 | Which Claude Code account answers. |
| **Task folder** 🪟 | Where sessions open for the tasks the assistant hands to Claude Code. |
| **Analyze files you drop on it** 🪟 | Summarizes files you drop on the pet. |

### Answers

🪟 *Claupet Console only.* Who answers each question: no AI, the local model or the cloud.

| Option | What it does |
|---|---|
| **No AI** | Always on, 0 tokens. |
| **Local model** | *Windows.* Qwen3.5 0.8B, 2B or 4B; the row below downloads it, shows the progress or deletes it. |
| **Graphics card** | *Windows.* Automatic, Always or Never. |
| **Free the memory after** | *Windows.* Minutes without use before the local model frees the memory. |
| **Cloud** | The cloud model to use. |
| **Agent that answers** | Claude Code, Codex, Gemini CLI, Copilot CLI or OpenCode. Shown when one other than Claude Code is installed. |
| **Model** | That agent's model, when it isn't Claude Code. |
| **Who answers first › Mode** | Default, Token saver, Only on this computer or Custom (with a row per type of question). |
| **If it doesn't understand › Pass to the next engine** | How far a question goes when it isn't understood. |
| **Show who answered** | A chip below each answer. |
| **Weather › My city** | For the weather: by IP, the Windows location or a city you type. |
| **Savings › This week, without the cloud** | How many answers didn't spend tokens. |

### Permissions, voice and keys

| Option | What it does |
|---|---|
| **Permissions** 🪟 | One switch per capability (screenshots, calendar, notes, reminders, windows, computer, brightness, status, clipboard, folders). Off: it asks the first time. |
| **Microphone** | Talk to it with your voice. Downloads the Whisper model the first time. |
| **Push-to-talk key** 🪟 | Right Ctrl (default), Right Alt, Right Shift or another one you record. |
| **Read answers aloud** | Answers are spoken. |
| **Voice** 🪟 | Female or Male (Claupet's voice) or the system one. |
| **Chat shortcut** 🪟 | *Windows.* Ctrl+Alt+Space, or another combination you record. |
| **Copilot key** 🪟 | *Windows.* The Copilot key opens the chat or, with the microphone on, listens. |
| **Keyboard shortcuts › View…** 🪟 | *Windows.* The list of shortcuts, and whether another app is using any of them. |

More details in [Assistant and voice](asistente-y-voz.md).

## Extensions

🪟 *Claupet Console and Windows only.* The catalog of official extensions and the installed ones, installing
from a `.claupet` file, the slots and the local API.
[Extensions](extensiones.md) explains it.

## Island

The island at the top edge: the chat, permissions and the weekly recap.

| Option | What it does |
|---|---|
| **Island at the top edge** | Turns on the island. |
| **Island model** | Who answers in the island chat ("Same as your sessions", by default). |
| **Open on hover** | Opens with the cursor over it; off, with a click. |
| **Visible while something is working** 🪟 | Stays compact and in view while any session is working. |
| **Island permissions and questions › Set up…** 🪟 | Adds the hook to answer Claude Code's permissions on the island. |
| **Weekly recap on Mondays** 🪟 | Every Monday, how your week went. |
| **This week's recap › View now** 🪟 | Shows it right away. |

## Accounts

🪟 *Claupet Console only.* The Claude Code accounts and other agents Claupet follows.

| Option | What it does |
|---|---|
| **Claude Code** | Each account, and whether its memory is its own or shared with another. |
| **Add account…** | Adds another config folder (see [Getting started](primeros-pasos.md#your-claude-code-accounts)). |
| **Other agents** | A switch for each agent found (Codex CLI, Gemini CLI, GitHub Copilot CLI): whether it's followed in Usage and Activity. |

## Consumption

🪟 What every agent spent on this computer (Claude Code, Codex, Gemini CLI, OpenCode and Copilot CLI), by model. It's
read from their files: it doesn't use their accounts or spend tokens. The first time it reads the last 31 days (it can
take a few seconds); after that, every minute, only what's new.

| Part | What it shows |
|---|---|
| **Period** | Today (by hour), 7 days, 30 days or this month (by day). With more than one Claude Code account, you also pick the account. |
| **Top strip** | The agents (clicking one hides it or shows it again) and the totals: responses, output tokens, input tokens (with what was read from cache), reasoning tokens and the cost. |
| **Trend** | Stacked areas by agent or by model, of output tokens, input tokens or responses. Hovering shows each step. |
| **By model** | One row per model with its agent and provider, responses, input, cache, output, reasoning, its trend and its share of the output. Click a column to sort. |
| **Output split** | A donut by model or by agent. |
| **Activity by hour** | The responses of the last 7 days, by day and hour. |
| **Limits** | The ones Claude Code and Codex write, with when they reset. |
| **By project** | Each session's repository (worktrees count in theirs). |
| **Export CSV** | The period's by-model table, for a spreadsheet. |

The cost only shows up if the agent writes it: OpenCode, in dollars; Copilot CLI, in premium requests. Claude Code,
Codex and Gemini CLI don't write it, and Claupet doesn't estimate it. Only the agents followed in
[Accounts](#accounts) count.

## Terminal

🪟 *Claupet Console only.* How Claupet Terminal sessions look: font, size, line spacing, text color,
background, session list, animations and linked projects.
[Claupet Terminal](terminal.md#settings--terminal) explains it.

---

[← Assistant and voice](asistente-y-voz.md) · [Index](README.md) · [Extensions →](extensiones.md)
