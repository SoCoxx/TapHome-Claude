# TapHome Claude

A Claude assistant inside the TapHome Windows app: a "✦ Claude" button in the bottom-right corner of the main window (or Ctrl+Shift+K) opens a chat window. You type a task in Slovak or English, and Claude does it with the `th` skill and the tools of [TapHome-Core-WS](../TapHome-Core-WS).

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

## Use

1. Close the TapHome app from the Store. While it runs, the copy exits at once as a second instance.
2. `powershell -ExecutionPolicy Bypass -File start.ps1`
3. Log in to the Core in the copy once. An unpackaged copy keeps its settings apart from the Store app.

Log: `%LOCALAPPDATA%\TapHomeClaude\hook.log`. Environment overrides: `TAPHOME_CORE_WS` (the clone), `TAPHOME_CLAUDE_EXE` (claude.exe).

## Known limits

- A TapHome update can break the hook (Avalonia version, window structure). `start.ps1` re-copies and rebuilds on a version change.
- The app sends crash reports to TapHome via Sentry. A crash caused by the hook would reach them too.
- The assistant only knows the app window's title, not the device or rule currently open.
