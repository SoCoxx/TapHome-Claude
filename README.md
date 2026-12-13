# TapHome Claude

A Claude assistant inside the TapHome Windows app: a "✦ Claude" button in the bottom-right corner of the main window (or Ctrl+Shift+K) opens a chat window. You type a task in Slovak or English, and Claude does it with the `th` skill and the tools of [TapHome-Core-WS](https://github.com/SoCoxx/TapHome-Core-WS).

Personal proof of concept. It is not affiliated with TapHome, and it runs their app in a way they don't support.

## How it works

- **The Store app is not modified.** `start.ps1` copies its `TapHome.Client.Desktop.Avalonia` folder to `%LOCALAPPDATA%\TapHomeClaude\app` (again after every Store update) and starts the copy with `DOTNET_STARTUP_HOOKS` set to the hook DLL. The app is self-contained .NET 10 without trimming, so the runtime loads the hook before the app's `Main`.
- **The hook** (`hook/`) waits for Avalonia's main window, adds the button to the root panel of the window's template (TapHome's windows have no overlay layer), and opens `ClaudeWindow`. It is compiled against the copy's own Avalonia assemblies.
- **The agent is Claude Code in headless mode.** Every message runs `claude -p --output-format stream-json` in the TapHome-Core-WS clone, so the project skill `th` applies as it does in the terminal. The next message continues the same session (`--resume`). `claude.exe` is taken from `TAPHOME_CLAUDE_EXE`, `PATH`, `~/.local/bin` or the newest VS Code extension. It uses your existing Claude Code login.

## Safety

Headless mode can't ask for permission, so the tools are a fixed allow list (`ClaudeRunner.cs`):

- **Writes off (default):** only the read-only tools (`find`, `why`, `rule`, `history`, `ask`, `dump`, `export`, …). Any command containing `--write` or `--send` is denied.
- **"Povoliť zápisy na Core" on:** adds `control`, `rule-edit`, `rules-write`, `rules-full`, `devices-write`, `media`, Edit and Write. The skill's own rule still applies: plan first, write only after you say yes in the next message.
- **Always denied:** `UNTESTED_OK`, `version.mjs accept` (do these in a terminal), and the PowerShell tool. Headless Claude Code on Windows otherwise runs commands through PowerShell, where the `Bash(...)` rules don't match.

With the **Debug** switch on, the chat also shows every command Claude runs (`▸ …`) and every refused one (`⚠ zamietnuté: …`). The system prompt steers Claude away from what is refused (loops, `;` chains, `awk`/`sed`/`sort`/`uniq`/`cut`); `grep`, `head`, `tail` and `wc` are allowed explicitly.

## Requirements

| What | Why |
|---|---|
| Windows x64 | the app and the hook |
| TapHome app from the Microsoft Store | `start.ps1` copies it; it must be closed while TapHome Claude runs |
| .NET SDK that can build `net10.0` | `start.ps1` builds the hook on every start. No separate .NET runtime: the app is self-contained |
| Claude Code (`claude.exe`), logged in | the agent itself. Every question counts against your Claude usage (so far the equivalent of $0.15–0.35 per question) |
| Git for Windows (Git Bash) | Claude Code on Windows runs commands through it. The PowerShell tool is denied |
| Node.js 20 or newer | the TapHome-Core-WS tools |
| A TapHome-Core-WS clone | the tools (`probe/*.mjs`) and the `th` skill (`.claude/skills/th`). Claude runs in the clone, so the skill loads by itself. Default `%USERPROFILE%\GIT\TapHome-Core-WS`, or set `TAPHOME_CORE_WS` |
| `config.json` in the clone | the Core's IP address, a local admin user, and the password salt (`node probe/auth.mjs` fills it in). See the TapHome-Core-WS README |
| Network | the Core's LAN, and internet for Claude |

## Use

1. Close the TapHome app from the Store. While it runs, the copy exits at once as a second instance.
2. Run `powershell -ExecutionPolicy Bypass -File start.ps1`, or use a desktop shortcut to the same command (window style "Minimized"). The script refuses to start while the Store app or TapHome Claude is already running. It reports that, and any failure, in a message box, so the minimized window can't hide it.

The copy shares the Store app's login and settings, so no second login is needed.

Log: `%LOCALAPPDATA%\TapHomeClaude\hook.log`. Environment overrides: `TAPHOME_CORE_WS` (the clone), `TAPHOME_CLAUDE_EXE` (claude.exe).

## When something stops working

- **TapHome updated from the Store:** `start.ps1` notices the new version, re-copies the app and rebuilds the hook. If TapHome changed its window structure and the button doesn't appear, Ctrl+Shift+K still opens the chat (check `hook.log`).
- **Core updated:** the tools print `UNTESTED Core` and refuse to write until `node probe/version.mjs accept` is run in a terminal. TapHome Claude never runs it.
- **VS Code or its Claude Code extension removed:** `claude.exe` is gone. Install Claude Code on its own, or set `TAPHOME_CLAUDE_EXE`.
- **Logged out of Claude Code:** every question ends with an error until you log in again.

## Known limits

- A TapHome update can break the hook (Avalonia version, window structure). `start.ps1` re-copies and rebuilds on a version change.
- The app sends crash reports to TapHome via Sentry. A crash caused by the hook would reach them too.
- The assistant only knows the app window's title, not the device or rule currently open.
