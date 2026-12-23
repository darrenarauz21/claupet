# 🪟 Claupet Console

**English** · [Español](../es/console.md)

Claupet's big window: the chat, the Terminal, the editor, Canvas, Projects and every setting, all in one place.

**On this page:** [How to open it](#how-to-open-it) · [The rail](#the-rail) · [Chat](#chat) ·
[Editor](#editor) · [Browser](#browser) · [Canvas](#canvas) · [Projects](#projects) · [Settings](#settings) · [Shortcuts](#shortcuts)

## How to open it

Any of these opens the Console (or brings it to the front, if it's already open):

- **Claupet Console** in the icon's menu.
- **All settings › Open**, at the bottom of quick settings.
- Its Start menu or desktop shortcut (Windows).
- Opening Claupet again while it's already running.

There's only one Console at a time. It uses the light or dark mode and the color or theme you pick in
**Settings › Appearance**.

> [!NOTE]
> The chat and settings are handled by Claupet, the one in the tray. If it isn't running, the Console says
> so and offers **Open Claupet**. The Terminal and the editor work the same without it.

## The rail

On the left, a rail with seven buttons:

| Button | What for |
|---|---|
| 💬 **Chat** | Talk to Claupet and keep your conversations. |
| ⌨️ **Terminal** | Agent sessions and shells in blocks. It has its own page: [Claupet Terminal](terminal.md). |
| 📝 **Editor** | Open and write documents and code. |
| 🎨 **Canvas** | Live documents you and any AI edit together. |
| 📊 **Projects** | Your projects' plans: board, timeline, diagram and metrics. |
| 🧑‍🔬 **Specialists** | Agents with their role, instructions and tools (experimental). |
| ⚙️ **Settings** | All of Claupet's options, by section. |

### Search the whole Console

**Ctrl+Shift+K**, from any section, searches the whole Console: the sections, the Settings options, the Terminal
tabs, the editor's files (open and recent), the canvases, the plans and the chats. Accents and capitals don't matter;
the arrows choose, **Enter** goes to the result and **Esc** closes.

Inside a section, **Ctrl+K** searches only that section: in Settings, Canvas and Projects.

## Chat

On the left, the list of conversations; on the right, the open one.

- **Quick conversation:** the same one as on the island and in the pet's bubble.
- **Saved ones:** each with its title, grouped into Today, Yesterday, This week and Earlier. They're saved on
  this computer.

### How to chat

1. Press **New chat** (or pick a conversation from the list).
2. Type in "Write to Claupet", or tap one of the starters an empty conversation shows. **Enter** sends and
   **Shift+Enter** adds a new line.
3. **Attach files** adds files from one folder: they show above the box, with an **×** to remove them, and the
   assistant reads them when you send, with or without text.
4. **Talk** listens with Claupet's microphone (turned on in **Settings › Assistant**). What it understands stays in
   the box, so you can send it with **Enter**; tap the microphone again to finish sooner.
5. While it's answering, **Stop** cuts it off.

Next to the box you can **Change model** (**Automatic**, which picks the model and effort to fit the
question; "Same as your sessions"; Haiku, Sonnet, Opus or Fable) and turn on **Read answers aloud**. Code
blocks come with **Copy**, and below each answer you can see who answered.

> [!TIP]
> It's the same assistant as the pet's and the island's, with fuller answers.
> [Assistant and voice](asistente-y-voz.md) explains it.

To delete a saved conversation, use **Delete the conversation…** (it asks you to confirm). The quick one is
emptied with **Clear the conversation**.

## Editor

A simple editor for documents and code.

| What | How |
|---|---|
| **Text** | Markdown shows without its marks (headings, bold, links, bullets), except on the cursor's line. |
| **Code** | Line numbers and colors for C#, JavaScript, Python, PowerShell, SQL, HTML, CSS, JSON, XML and more. |
| **Project files** | The left panel (**Ctrl+B**) shows the project folder as a tree, with each file's git status; what .gitignore ignores shows with the eye. Create files and folders, **F2** renames, **Delete** moves to the Recycle Bin (with **Undo**) and dragging moves. Switch projects at the top. |
| **Quick open** | **Ctrl+P** finds by name with skipped letters ("edp" finds EditorPane); "file:40" opens at line 40. |
| **Search in files** | **Ctrl+Shift+F**, with match case, whole word, regular expression and "Only in" ("Console/*.cs"). A click opens at that line. |
| **Outside changes** | If an agent or another program changes an open file, it reloads on its own (Ctrl+Z brings it back). If you have unsaved changes, it asks what to keep; saving doesn't overwrite anything without asking either. |

| Key | What it does |
|---|---|
| Ctrl+N | New |
| Ctrl+O | Open… |
| Ctrl+S | Save |
| Ctrl+Shift+S | Save as… |
| Ctrl+W | Close |
| Ctrl+P | Quick open |
| Ctrl+Shift+F | Search in files |
| Ctrl+B | Show or hide the project files |

It saves in UTF-8 and, if you close a file with changes, asks first. Tabs get a dot when there are unsaved changes.

## Browser

To see the page you're building without leaving Claupet. It uses the system's web engine: WebView2 on Windows, WebKit
on macOS and WPE WebKit or WebKitGTK 4.1 on Linux.

- **How it opens.** It's a panel for any section, hidden until you open it: with the globe in the top bar or with
  **Ctrl+Shift+B** (the same close it, in any of its positions). When you click a local address in the Terminal
  (localhost, 127.0.0.1, [::1] or 0.0.0.0, also written without http:// like "localhost:5173"), it opens in a tab of the
  panel; other addresses still open in your browser.
- **Where it goes.** The three icons next to the tabs choose its position, and the last one is remembered:
  - **On the side** (the default): right next to the section. In the Terminal it goes between the session and its right
    panel (Branches, Changes, Processes, History), which moves after the Browser. Drag its left edge to change the width.
  - **Below**: under the section, across its full width. Drag its top edge to change the height.
  - **In a separate window**: the Browser moves to its own window, with its tabs, which you can move and resize freely
    (for example, to another monitor). **Back to the panel** returns it to its last position in the Console. Closing that
    window hides the Browser, like closing the panel: the tabs stay. It closes with the Console and next time it opens
    where you left it (if that monitor is gone, on one you can see).

  When you change its position, the pages stay as they were. The width, the height and the window's place are remembered.
- **Tabs.** **+** or **Ctrl+T** opens another, **Ctrl+W** or the middle mouse button closes it and **Ctrl+Tab** moves
  to the next. A link goes to the tab already showing that server; otherwise to the current one if it's empty, or to a
  new one. Links on a page that open a new window also go to another tab.
- **The bar.** Back, forward, reload (stop while loading) and the address with the page title. What you type without
  http:// gets http:// if it's local and https:// if it's a domain; anything that doesn't look like an address isn't sent
  to a search engine: you get a notice. On the right: the screen size, the console errors (if there are any), developer
  tools (on Windows; on macOS and Linux, right-click › Inspect Element) and open in the system browser. Next to the tabs,
  after where it goes: enlarge it (and back) and the **×**, which closes the panel.
- **Screen size.** The phone button, in each tab's bar, chooses how the page is shown: **Fit to panel** (the default),
  **Mobile** (390 × 844), **Tablet** (820 × 1180), **Desktop** (1440 × 900) or **Other…** (the width and height you
  type, like "1280 × 800"). With one chosen, the page sees that width, centered on a neutral background; the bar shows it
  ("390 × 844") with a button to rotate it. Only the width the page sees changes: it doesn't pretend to be a phone (the
  user agent stays the same). Each tab has its own, and it fits on the side, below and in the separate window, also when
  you change its place or size.
  - If it doesn't fit in the panel, it's shrunk and the bar says to what percentage; the page still sees the same width.
  - On Windows it shrinks down to 25 %. Any smaller doesn't fit: the area scrolls, with its scroll bars.
  - On macOS and Linux it shrinks as much as needed. If the engine doesn't allow shrinking it, it's shown at full size
    cropped to what fits, and the bar tells you what width the page really sees.
- **Errors from the page console.** Each tab reads its page's `console.error` and `console.warn`, uncaught exceptions,
  unhandled promise rejections and failed requests (4xx, 5xx or network). If there are any, the bar shows how many errors
  (in red) and warnings (more subtle). Clicking it opens a drawer at the bottom with the list: kind, message, file and
  line, and time. At the top, the **Errors**, **Warnings** and **All** filters, and its buttons: keep on reload (the pin),
  copy everything as text, clear, **Pass to the session** and close.
  - **Pass to the session** puts a summary in the box of the Terminal's selected session, without sending it, so you can
    review it: the first 20 of what's shown, each one trimmed, with addresses without what comes after "?".
  - They're cleared when you go to another page. Reloading the same page clears them too, unless they're kept.
  - It keeps the last 200 per tab, each trimmed to 2000 characters, and holds back a page that sends too many at once (it
    says how many it discarded). What the page says is only shown as text.
  - On Windows it's read through WebView2's developer tools, from the start of the page. On macOS and Linux, with a
    script added to the page when it starts loading; if the engine doesn't allow it (WPE), only once it finishes
    loading, and the drawer says so: what the page said before isn't seen.
- **Hidden pages keep running.** When you close the panel or switch tabs, the page isn't closed: its audio, videos and
  timers keep going until you close its tab or Claupet Console.
- **Each project remembers its last page** (only pages on this computer, without what comes after "?" or "#"): with no
  page open, the Browser offers it.
- **If it doesn't load**, it says why (for example, that nothing is responding on that port) and offers **Retry**. The
  notice names only the server ("127.0.0.1:5173"), without the path or what comes after "?", where there may be a token;
  the bar still shows the full address.
- **It has its own profile**, in Claupet's data folder (`Navegador`), apart from Canvas's. A web page can't open files on your computer: a file opens if you type it in the bar. Links to other apps
  (mailto:, app protocols) don't open.
- **Permissions and downloads.** On Windows it denies permissions (camera, microphone, location, notifications) and
  doesn't download files: it tells you and, if it's a web address, offers to get the file with your browser. On macOS and
  Linux, permissions and downloads follow what the system's engine does.

## Canvas

Live documents you and any AI edit together, canvas style. A canvas is a list of sections, each with its kind:

| Kind | What it is |
|---|---|
| **Text** | Markdown: headings, lists, tables, links. |
| **Code** | In any language. |
| **HTML** | A whole page or app (with its CSS and JavaScript). On Windows it shows and works inside the canvas, sandboxed; on macOS and Linux, through the button that opens it in the browser. |
| **Diagram** | Mermaid. Flowcharts are drawn by the app; the rest (sequence, Gantt, class, state…), on Windows, by Mermaid, which comes inside the app and needs no internet. On Linux and macOS they show as code. In the browser and the PDF they all show drawn. |
| **SVG**, **Data** (JSON or CSV, shown as a table or chart) and **Image** | Graphics, tables and results, images. |
| **Plan** | Stages and tasks with a summary, a board and a timeline. |

**Whiteboard and design board.** They use the system web engine: WebView2 on Windows, Safari's on macOS and WebKitGTK
(or WPE WebKit) on Linux; if it's missing on Linux, install `libwebkit2gtk-4.1` and click **Retry**. The same goes for
live HTML, SVG and Mermaid sections. You can turn them off in **Settings › Canvas**.

**Mermaid on the whiteboard.** While drawing, the **Mermaid diagram** button on the rail (or **Insert Mermaid diagram**
in the **…** menu) opens a small box: paste or type the diagram, check the preview and click **Insert**. It goes in as
elements you can edit. Pasting a diagram on the whiteboard opens the same box, which also lets you paste it as text, and
if the diagram has an error, the box says so. Flowcharts, sequence and class diagrams go in as elements; the rest (Gantt,
pie…) as an image. Agents can draw a Mermaid diagram on the whiteboard too; if you don't have it open, it is drawn when
you open it.

**With agents.** Ask an agent in the [Terminal](terminal.md) to "do it in a canvas": Claude Code, Codex, Gemini CLI and
Copilot get Claupet Canvas when they start (it's an MCP server), whatever model they use. The canvas shows up in the
Canvas list and updates while the agent edits it; what just changed is highlighted for a moment. The Console doesn't
switch views on its own: when the session ends its turn, a notice at the bottom right says which session finished which
canvas, with **View canvas** and **Close**. The agent doesn't rewrite
everything: it changes the piece it needs, so you can keep writing in another section. What you ask from the canvas
(Ctrl+J or the design desk's chat) goes to a session of the canvas's project, never to another project's; if there is
none, one opens in its folder.

**The list.** Canvases are grouped by the project (the folder) they were made in, like the Terminal's sessions: first
the one with the most recent canvas and, at the end, those that belong to no project. Tap a project's title to fold it.
Each canvas shows a colored dot for each agent that worked on it and the models it used, together (for example, "Opus
5.5, Fable 5.2"; changes made before 2.7.1 didn't record the model and show the agent), you last, and how long ago it
changed, which updates on its own. Hover to see each agent with its models; versions and sections also say which model
made them. **Search** finds by title, by project, by agent or by model.

**Delete.** A deleted canvas goes to the trash: **Undo**, in the notice, brings it back with its whole history. After 30
days it's deleted for good.

**Comments.** Each section's comment button leaves a note (for the AI or for yourself). Agents read them, reply and mark
them resolved.

**Versions.** Every change, yours or an agent's, is a new version. **Versions** shows who changed what and lets you go
back to an earlier one (the current one is kept).

**Edit.** Each section's pencil opens it for typing. Ctrl+Enter or a click outside saves it, and so does switching canvas
or closing the window; **Esc discards what you typed**. Ctrl+K searches and inserts, Ctrl+N creates a canvas and Ctrl+J
asks the AI for a change.

**Link to a plan.** The link button in the bar links the canvas to a plan. Its progress shows in the bar and, when you
touch it, its details open in [Projects](#projects). A canvas links to one plan; a plan can have several canvases. An
agent can link them too.

**Export.** PDF, Word, Markdown, an HTML page that opens on its own in any browser, or JSON. Also **View in the browser**.
PDF needs Microsoft Edge, Google Chrome or Chromium; each HTML or SVG section gets its own pages, whole and in its
colors. The HTML page draws its diagrams without internet; with them it is about 6 MB larger. In Word, diagrams and
HTML go in as text.

**From other apps.** **⋯ › Use from other apps** copies the MCP configuration to paste into Claude Desktop, Cursor,
VS Code or any app with MCP: their models will see and edit the same canvases. By hand, the command is
`Claupet --canvas-mcp`.

They're kept in Claupet's data folder, under `Canvas` (on Windows, `%APPDATA%\Claupet\Canvas`).

## Projects

The plans (`*.plan.json`) in the folders linked in the Terminal, each with its progress and delays. AIs write them (with the
`plan_*` tools) or you do: the file stays in the project's folder, and whatever changes there shows up on its own. The **+**
creates a plan or opens one from another folder.

| View | What it shows |
|---|---|
| **Summary** | Progress, what's overdue and blocked, what can be done now, and each stage. |
| **Board** | Tasks by status. Drag a card to another column to change its status. |
| **Timeline** | Bars by day, dependencies, milestones and today's line. |
| **Diagram** | What depends on what. Hovering highlights a task's chain; Ctrl+wheel zooms. |
| **Metrics** | Actual progress against ideal, and actual hours against estimated. |
| **Activity** | Who did what and when, since Claupet has been watching the plan. |

**Search.** Above the list you search by project or task; the magnifier in the bar dims what doesn't match inside the plan,
and **Ctrl+K** searches all of them. The funnel filters by overdue, blocked, ready or in progress. Keys 1 to 6 switch views.

**A task.** Tapping it opens its details: its status (saved to the file), hours, what it needs and what's waiting on it.
**Work on this** sets the task in progress and opens a Claude Code session in the project's folder that starts working right
away: with the plan, the stage, the notes and what's already done, and the instruction to mark the task when it's finished. The
bar at the bottom asks a session in that same folder for a change (if there's none, it opens one that starts with your request).

**The plan's canvases.** The canvas button in the bar opens the ones linked to this plan or creates a new one, already linked.

**Export to PDF.** The button in the bar saves the current view or the whole plan as a report: white letter pages, with the
same content in tables and charts made for reading or printing, whatever your theme. What doesn't fit continues on the
next page.

## Specialists

> [!NOTE]
> **Experimental.** This view isn't finished yet: it may change or fail.

A specialist is an agent with a name, role, instructions and tools. For example, a "PR reviewer" with Claude Code,
its review rules and the GitHub server. You use it inside any Terminal tab (picking it in the box or with `@`, see
[Terminal](terminal.md#specialists-and-other-sessions)) or open it separately, in its own tab.

- **+** creates one. You type the name and role in place; tap the big icon to change its color and icon.
  Everything saves on its own.
- **Agent**: Claude Code, Codex, Gemini, Copilot or OpenCode. With Claude Code you also pick the model and effort.
- **Folder**: where it opens; if you don't pick one, in the project you're using.
- **Tools**: Claupet's canvas and the MCP servers of your extensions. The shield says whether the agent asks
  before using each one or uses it without asking. **+** takes you to extensions to add more.
- **Search**, above the list, filters by name or role.
- **▶ Open** opens it as a Terminal tab (in the list, ▶ shows up on hover). It also shows up in the Terminal's **+** menu.
- The ones extensions bring are under **From extensions**, read-only: **Duplicate** makes your own copy.
- **⋯** has **Export as .json**, to share it.

## Settings

All of Claupet's options, in sections: **General**, **Alerts**, **Appearance**, **Pet**, **Assistant**,
**Extensions**, **Island**, **Accounts**, **Skills**, **Consumption** and **Terminal**. The icon's quick
settings only have the everyday ones; everything is here.

Dropdown lists work with the keyboard too: the arrows, **Enter** to choose and **Esc** to close.

At the top of the section list, the **Search settings** field searches every option: click it, or press Ctrl+K inside Settings. The search opens over the field, with the results below; choosing one takes you to that option and highlights it for a moment.

Every option is explained in [Settings](ajustes.md).

## Shortcuts

*Windows only.* In **Settings › General › Shortcuts**:

- **In the Start menu** (on by default).
- **On the desktop**.

Both open Claupet Console with Claupet's icon. If Claupet wasn't running, they start it too.

---

[← Usage, activity and history](uso.md) · [Index](README.md) · [Claupet Terminal →](terminal.md)
