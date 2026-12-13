using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace TapHomeClaude;

// Runs one turn of Claude Code in headless mode (`claude -p`) in the TapHome-Core-WS clone, so the
// project's `th` skill and tools are available, and streams what happens as display lines.
// Conversation continuity: the session id from the first turn is passed to `--resume` on the next.
internal sealed class ClaudeRunner
{
    public string? SessionId { get; private set; }
    public bool Running => _proc is { HasExited: false };

    public event Action<string>? Output;   // called on a worker thread
    public event Action<string>? Tool;     // one line per tool call; worker thread
    public event Action<string>? Denied;   // one line per refused tool call; worker thread
    public event Action<string>? Info;     // run summary and errors; worker thread
    public event Action? Finished;          // called on a worker thread

    Process? _proc;

    // Read-only tools of TapHome-Core-WS. Anything not listed is denied (headless mode can't ask).
    static readonly string[] ReadTools =
    {
        "Read", "Grep", "Glob", "Skill",
        "Bash(node probe/find.mjs *)", "Bash(node probe/why.mjs *)", "Bash(node probe/rule.mjs *)",
        "Bash(node probe/history.mjs *)", "Bash(node probe/ask.mjs *)",
        "Bash(node probe/dump.mjs)", "Bash(node probe/dump.mjs *)",
        "Bash(node probe/export.mjs)", "Bash(node probe/export.mjs *)",
        "Bash(node probe/modbus-health.mjs)", "Bash(node probe/modbus-health.mjs *)",
        "Bash(node probe/version.mjs)", "Bash(node probe/auth.mjs status)",
        "Bash(node probe/diff.mjs *)", "Bash(node probe/media.mjs list*)",
        "Bash(node probe/script-check.mjs *)",
        // Output filters that can neither write files nor run commands.
        "Bash(grep *)", "Bash(head *)", "Bash(tail *)", "Bash(wc *)",
    };

    static readonly string[] WriteTools =
    {
        "Bash(node probe/control.mjs *)", "Bash(node probe/rule-edit.mjs *)",
        "Bash(node probe/rules-write.mjs *)", "Bash(node probe/rules-full.mjs *)",
        "Bash(node probe/devices-write.mjs *)", "Bash(node probe/media.mjs *)",
        "Edit", "Write",
    };

    // Never, whatever the switch says: the user approves these in a terminal, not here.
    // PowerShell is denied as a whole: headless Claude Code on Windows otherwise runs the tools
    // through it, where the Bash(...) rules above don't apply and every command is refused.
    static readonly string[] AlwaysDenied =
    {
        "PowerShell", "Bash(*UNTESTED_OK*)", "Bash(node probe/version.mjs accept*)",
    };

    // With writes off, also deny the write flags of tools that are otherwise read-only.
    static readonly string[] ReadOnlyDenied =
    {
        "Bash(*--write*)", "Bash(*--send*)",
    };

    public void Start(string prompt, bool allowWrites, string? appTitle, string coreWsDir)
    {
        var claude = FindClaude() ?? throw new InvalidOperationException(
            "claude.exe nenájdený (nastav TAPHOME_CLAUDE_EXE na jeho cestu)");

        var psi = new ProcessStartInfo(claude)
        {
            WorkingDirectory = coreWsDir,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        // Don't hand the startup hook down to anything Claude starts.
        psi.Environment.Remove("DOTNET_STARTUP_HOOKS");

        var a = psi.ArgumentList;
        a.Add("-p");
        a.Add("--output-format"); a.Add("stream-json");
        a.Add("--verbose");
        if (SessionId is not null) { a.Add("--resume"); a.Add(SessionId); }
        a.Add("--allowedTools"); foreach (var t in allowWrites ? ReadTools.Concat(WriteTools) : ReadTools) a.Add(t);
        a.Add("--disallowedTools"); foreach (var t in allowWrites ? AlwaysDenied : AlwaysDenied.Concat(ReadOnlyDenied)) a.Add(t);
        a.Add("--append-system-prompt"); a.Add(SystemPrompt(allowWrites, appTitle));

        var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var stderr = new StringBuilder();
        p.OutputDataReceived += (_, e) => { if (e.Data is { } l) HandleLine(l); };
        p.ErrorDataReceived += (_, e) => { if (e.Data is { } l) lock (stderr) stderr.AppendLine(l); };
        p.Exited += (_, _) =>
        {
            p.WaitForExit(); // drain the async readers
            if (p.ExitCode != 0)
            {
                string err; lock (stderr) err = stderr.ToString().Trim();
                Info?.Invoke($"✗ claude skončil s kódom {p.ExitCode}" + (err.Length > 0 ? ":\n" + err : ""));
            }
            Finished?.Invoke();
        };

        p.Start();
        _proc = p;
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        p.StandardInput.Write(prompt);
        p.StandardInput.Close();
        Log.Write($"turn started (writes={allowWrites}, resume={SessionId ?? "-"})");
    }

    public void Stop()
    {
        try { _proc?.Kill(entireProcessTree: true); } catch { }
    }

    public void Reset() => SessionId = null;

    static string SystemPrompt(bool allowWrites, string? appTitle)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Bežíš ako asistent vložený do TapHome aplikácie (okno „TapHome Claude“).");
        sb.AppendLine("Na všetko o TapHome Core použi skill th. Si v koreni klonu TapHome-Core-WS: nástroje spúšťaj ako `node probe/<nástroj>.mjs …`, bez `cd`.");
        sb.AppendLine("Odpovedaj po slovensky a stručne. Odpoveď sa zobrazí ako obyčajný text: žiadne markdown tabuľky, nadpisy ani tučné písmo; zoznamy s pomlčkou sú v poriadku.");
        sb.AppendLine("Používateľ tu nevie schvaľovať jednotlivé príkazy: čo nie je povolené, sa automaticky zamietne. Pred každým zápisom na Core napíš plán a skonči odpoveď; zapisuj až keď používateľ v ďalšej správe súhlasí.");
        sb.AppendLine("Každý nástroj spúšťaj samostatným príkazom (viac naraz môžeš poslať paralelne); cykly for/while a reťazenie cez ; sa zamietnu.");
        sb.AppendLine("Výstup nástrojov filtruj len cez grep, head, tail a wc, alebo vlastnými voľbami nástrojov (napr. history.mjs --agg 1d pre rozpis po dňoch). sort, uniq, cut, awk, sed, node -e, python ani zápis do súborov tu nie sú povolené a zamietnu sa; počítanie a zoskupovanie sprav sám z výstupu.");
        sb.AppendLine(allowWrites
            ? "Zápisy na Core sú povolené (prepínač v okne), stále však platí plán a súhlas podľa skillu."
            : "Zápisy na Core sú teraz vypnuté. Ak úloha vyžaduje zápis, priprav plán a povedz, že treba zapnúť „Povoliť zápisy“ a poslať súhlas.");
        if (!string.IsNullOrWhiteSpace(appTitle))
            sb.AppendLine($"Titulok okna TapHome aplikácie: {appTitle}");
        return sb.ToString();
    }

    void HandleLine(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var r = doc.RootElement;
            var type = r.GetProperty("type").GetString();

            if (r.TryGetProperty("session_id", out var sid) && sid.GetString() is { Length: > 0 } s)
                SessionId = s;

            switch (type)
            {
                case "assistant":
                    foreach (var block in r.GetProperty("message").GetProperty("content").EnumerateArray())
                    {
                        var bt = block.GetProperty("type").GetString();
                        if (bt == "text")
                            Output?.Invoke(block.GetProperty("text").GetString() ?? "");
                        else if (bt == "tool_use")
                            Tool?.Invoke("  ▸ " + DescribeTool(block));
                    }
                    break;

                case "result":
                    if (r.TryGetProperty("permission_denials", out var den) && den.ValueKind == JsonValueKind.Array)
                        foreach (var d in den.EnumerateArray())
                            Denied?.Invoke("  ⚠ zamietnuté: " + DescribeTool(d, "tool_name", "tool_input"));
                    var secs = r.TryGetProperty("duration_ms", out var ms) ? ms.GetDouble() / 1000 : 0;
                    var cost = r.TryGetProperty("total_cost_usd", out var c) ? c.GetDouble() : 0;
                    var err = r.TryGetProperty("is_error", out var ie) && ie.GetBoolean();
                    Info?.Invoke($"— {(err ? "chyba" : "hotovo")} ({secs:F0} s, ${cost:F3})");
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Write($"unparsed line ({ex.GetType().Name}): {Trunc(line, 300)}");
        }
    }

    static string DescribeTool(JsonElement e, string nameKey = "name", string inputKey = "input")
    {
        var name = e.TryGetProperty(nameKey, out var n) ? n.GetString() : "?";
        if (!e.TryGetProperty(inputKey, out var inp) || inp.ValueKind != JsonValueKind.Object)
            return name ?? "?";
        string? Get(string k) => inp.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var detail = name switch
        {
            "Bash" => Get("command"),
            "Skill" => Get("skill") ?? Get("command"),
            "Read" or "Edit" or "Write" => Get("file_path"),
            "Grep" or "Glob" => Get("pattern"),
            _ => null,
        };
        return detail is null ? name ?? "?" : $"{name}: {Trunc(detail.ReplaceLineEndings(" "), 160)}";
    }

    static string Trunc(string s, int n) => s.Length <= n ? s : s[..n] + "…";

    static string? FindClaude()
    {
        var env = Environment.GetEnvironmentVariable("TAPHOME_CLAUDE_EXE");
        if (!string.IsNullOrEmpty(env) && File.Exists(env)) return env;

        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            try
            {
                var f = Path.Combine(dir.Trim(), "claude.exe");
                if (File.Exists(f)) return f;
            }
            catch { }
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Path.Combine(home, ".local", "bin", "claude.exe");
        if (File.Exists(local)) return local;

        // Claude Code from the VS Code extension: the newest installed version.
        var ext = Path.Combine(home, ".vscode", "extensions");
        if (Directory.Exists(ext))
            return Directory.GetDirectories(ext, "anthropic.claude-code-*")
                .Select(d => Path.Combine(d, "resources", "native-binary", "claude.exe"))
                .Where(File.Exists)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
        return null;
    }
}
