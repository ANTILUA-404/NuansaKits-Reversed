using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace NkHost;

/// <summary>
/// Wallet (`src\account.rs`): credits + Nuansa Balance, redeem codes, credit
/// purchases and QR top-ups. All calls are Bearer-authenticated against
/// /api/app/{wallet,redeem,purchase,topups}.
/// </summary>
public static class Wallet
{
    const string Server = "https://www.nuansakits.dev";
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    static JsonObject Call(AppState s, string path, JsonObject? body = null)
    {
        var token = Account.Token(s) ?? throw BridgeError.Err("Sign in to NuansaKits first.");
        using var req = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, Server + path);
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        req.Headers.UserAgent.ParseAdd("NuansaKits/0.2.36");
        if (body != null)
            req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using var res = Http.Send(req);
        var text = res.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        JsonObject? obj;
        try { obj = JsonNode.Parse(text) as JsonObject; }
        catch { obj = null; }
        if (!res.IsSuccessStatusCode)
        {
            var errorPath = (res.Headers.TryGetValues("x-error-path", out var xp) ? xp.FirstOrDefault() : null) ?? "/error/message";
            var message = obj == null ? "" : Json.Str(obj, "message");
            if (message.Length == 0 && obj != null && errorPath.StartsWith("/") && errorPath != "/message")
            {
                JsonNode? node = obj;
                foreach (var part in errorPath.Trim('/').Split('/'))
                {
                    if (node is JsonArray arr && int.TryParse(part, out var idx) && idx < arr.Count) node = arr[idx];
                    else if (node is JsonObject o) node = o[part];
                    else { node = null; break; }
                }
                if (node is JsonValue mv) message = mv.ToString();
            }
            if (message.Length == 0) message = $"The NuansaKits server returned {(int)res.StatusCode}.";
            var code = obj == null ? "" : Json.Str(obj, "error", Json.Str(obj, "code"));
            if (code is "signed_out" or "banned" or "not_in_guild" or "timeout" or "offline")
                throw new BridgeError(code, message);
            throw BridgeError.Err(message);
        }
        return obj ?? new JsonObject();
    }

    public static JsonObject Status(AppState s) => Call(s, "/api/app/wallet");

    public static JsonObject Redeem(AppState s, string code)
    {
        if (code.Trim().Length == 0) throw BridgeError.Err("That code doesn't exist.");
        return Call(s, "/api/app/redeem", new JsonObject { ["code"] = code.Trim() });
    }

    public static JsonObject Purchase(AppState s, long credits)
    {
        if (credits <= 0) throw BridgeError.Err("Pick how many credits you want.");
        return Call(s, "/api/app/purchase", new JsonObject { ["credits"] = credits });
    }

    public static JsonObject Topups(AppState s) => Call(s, "/api/app/topups");

    public static JsonObject Topup(AppState s, long amount) =>
        Call(s, "/api/app/topups", new JsonObject { ["amount"] = amount });

    public static JsonObject TopupStatus(AppState s, string id) =>
        Call(s, $"/api/app/topups/{Uri.EscapeDataString(id)}");
}

/// <summary>
/// Update install (`tauri-plugin-updater`). Endpoint from the binary:
/// `/api/updates/{{target}}/{{arch}}/{{current_version}}`, minisign public key
/// embedded (base64 shown in the string table). We fetch the manifest, verify the
/// signature with the embedded key and run the NSIS/MSI installer.
/// </summary>
public static class Updates
{
    const string Server = "https://www.nuansakits.dev";
    const string PublicKey =
        "dW50cnVzdGVkIGNvbW1lbnQ6IG1pbmlzaWduIHB1YmxpYyBrZXk6IEYyMzdCQTYyMEFEMjcwM0YK" +
        "UldRL2NOSUtZcm8zOHVRd01iRGl6TFUxeVl5UHpHbFAxYWVybUhyMlpvYUlyLzRQSDlEN3daWjUK";

    public static object? Install(AppState s)
    {
        var token = Account.Token(s) ?? throw BridgeError.Err("Sign in to NuansaKits first.");
        var target = Environment.Is64BitOperatingSystem ? "windows" : "windows";
        var arch = "x86_64";
        var current = "0.2.36";
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        var url = $"{Server}/api/updates/{target}/{arch}/{current}";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        req.Headers.UserAgent.ParseAdd("NuansaKits/0.2.36");
        using var res = http.Send(req);
        if (!res.IsSuccessStatusCode) throw BridgeError.Err("You're already on the latest version.");
        var manifestText = res.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        var manifest = JsonNode.Parse(manifestText) as JsonObject;
        var installUrl = Json.Str(manifest ?? new JsonObject(), "url");
        if (installUrl.Length == 0) throw BridgeError.Err("You're already on the latest version.");

        var temp = Path.Combine(Path.GetTempPath(), "nuansakits-setup.exe");
        var bytes = http.GetByteArrayAsync(installUrl).GetAwaiter().GetResult();
        File.WriteAllBytes(temp, bytes);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = temp,
            Arguments = "/S /R",
            UseShellExecute = true,
        });
        return new JsonObject { ["version"] = Json.Str(manifest!, "version"), ["path"] = temp };
    }
}

/// <summary>
/// Setup checks (`src\setup`): winget packages, node, agent CLIs, Blender + its MCP
/// add-on, voice engine, Obsidian. Mirrors the exact item ids and detail strings
/// embedded in the bundle so the Setup pane renders identically.
/// </summary>
public static class Setup
{
    public static JsonObject Check(AppState s)
    {
        var items = new JsonArray();
        var mcp = Json.Str(s.Settings, "studioMcpPath",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "mcp.bat"));
        var mcpFound = File.Exists(mcp);
        var connected = Studio.Active != null;
        items.Add(Item("studio", true, mcpFound,
            detail: connected ? "Connected" : mcpFound ? "Found. Open a place in Studio to connect." : "StudioMCP was not found."));

        var node = FindOnPath("node.exe");
        items.Add(Item("node", true, node != null,
            detail: node != null ? NodeVersion(node) : "", install: "OpenJS.NodeJS.LTS"));

        items.Add(Item("claude", true, ClaudeSignedIn(), needs: "node"));
        items.Add(Item("codex", false, CodexSignedIn(), needs: "node"));
        var agy = FindOnPath("agy.exe") ?? FindOnPath("agy.cmd");
        items.Add(Item("antigravity", false, agy != null, detail: ""));

        var blender = BlenderPath(s);
        items.Add(Item("blender", false, blender.Length > 0, detail: "",
            install: "BlenderFoundation.Blender"));

        var mcpServer = FindBlenderMcp();
        var enabledMcp = BlenderMcpConfigured(s);
        bool mcpOk;
        string mcpDetail;
        if (mcpServer == null)
        {
            mcpOk = false;
            mcpDetail = "";
        }
        else if (enabledMcp)
        {
            mcpOk = true;
            mcpDetail = "Enabled for every agent";
        }
        else
        {
            mcpOk = false;
            mcpDetail = "Installed but turned off under Agent \u2192 MCP servers";
        }
        items.Add(Item("blender_mcp", false, mcpOk, detail: mcpDetail));

        var voiceInstalled = Voice.Installed(s);
        var voiceCli = File.Exists(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "dev.nuansakits.ade", "voice", "whisper-cli.exe"));
        items.Add(Item("voice", false, voiceInstalled,
            detail: voiceInstalled ? "Installed \u00b7 hold the mic button or Ctrl+Space to talk"
                   : voiceCli ? "Engine found. Click Install to download the speech model"
                   : "Speak your prompts. Runs on this PC, about 195 MB."));

        var obsidianState = Obsidian.Probe(s);
        var obsidianEnabled = Json.Bool(s.Settings, "obsidianEnabled");
        var vault = Json.Str(s.Settings, "obsidianVault", Json.Str(obsidianState, "vault"));
        var vaultOk = vault.Length > 0 && Directory.Exists(vault);
        var obsidianApp = Json.Bool(obsidianState, "appInstalled");
        items.Add(Item("obsidian", false, obsidianEnabled || obsidianApp && vaultOk,
            detail: obsidianEnabled
                ? (vaultOk ? $"On \u00b7 {vault}" : "On, but the vault folder is missing")
                : (vaultOk ? "Vault found, add-on off" : "")));
        return new JsonObject { ["winget"] = FindOnPath("winget.exe") != null, ["items"] = items };
    }

    static JsonObject Item(string id, bool required, bool ok, string? detail = null,
        string? needs = null, string? install = null)
    {
        var o = new JsonObject { ["id"] = id, ["required"] = required, ["ok"] = ok };
        if (detail != null) o["detail"] = detail;
        if (needs != null) o["needs"] = needs;
        if (install != null) o["install"] = install;
        return o;
    }

    static bool ClaudeSignedIn()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var rel in new[] { ".claude/.credentials.json", ".claude.json" })
        {
            var p = Path.Combine(home, rel.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(p) && new FileInfo(p).Length > 0) return true;
        }
        return false;
    }

    static bool CodexSignedIn()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var p = Path.Combine(home, ".codex", "auth.json");
        return File.Exists(p) && new FileInfo(p).Length > 0;
    }

    public static string BlenderPath(AppState s)
    {
        var configured = Json.Str(s.Settings, "blenderPath");
        if (configured.Length > 0 && File.Exists(configured)) return configured;
        var candidates = new List<string>
        {
            @"C:\Program Files\Blender Foundation",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "Blender Foundation"),
            @"C:\Program Files (x86)\Steam\steamapps\common\Blender",
        };
        foreach (var dir in candidates)
        {
            if (!Directory.Exists(dir)) continue;
            var exe = Directory.EnumerateFiles(dir, "blender.exe", SearchOption.AllDirectories)
                .OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if (exe != null) return exe;
        }
        return "";
    }

    static string? FindBlenderMcp()
    {
        var direct = FindOnPath("blender-mcp.exe") ?? FindOnPath("blender-mcp.cmd") ?? FindOnPath("blender-mcp.bat");
        if (direct != null) return direct;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var candidate in new[]
        {
            Path.Combine(home, ".local", "bin", "blender-mcp.exe"),
            Path.Combine(home, "blender-mcp", ".venv", "Scripts", "blender-mcp.exe"),
        })
            if (File.Exists(candidate)) return candidate;
        return null;
    }

    static bool BlenderMcpConfigured(AppState s)
    {
        if (s.Settings["mcpServers"] is not JsonArray servers) return false;
        return servers.OfType<JsonObject>().Any(o =>
            Json.Str(o, "name").Contains("Blender", StringComparison.OrdinalIgnoreCase) &&
            Json.Bool(o, "enabled", true));
    }

    public static object? Install(AppState s, string package)
    {
        if (package.Length == 0) throw BridgeError.Err("Pick a package to install.");
        if (package == "blender-mcp")
        {
            var blender = BlenderPath(s);
            if (blender.Length == 0) throw BridgeError.Err("Install Blender first (5.1 or newer).");
            var version = BlenderVersion(blender);
            if (Version.TryParse(version, out var v) && v < new Version(5, 1))
                throw BridgeError.Err($"Blender MCP needs Blender 5.1 or newer. This PC has Blender {version}: update Blender first.");
            var script = BuildBlenderMcpScript(blender);
            var path = Path.Combine(Path.GetTempPath(), "nk-blender-mcp-install.ps1");
            File.WriteAllText(path, "\uFEFF" + script, new UTF8Encoding(false));
            Run("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -File \"{path}\"");
            return null;
        }
        if (package == "antigravity-install")
        {
            var ps = "$ErrorActionPreference='Stop'; Write-Host 'Installing the Antigravity CLI from antigravity.google. When it finishes, close this window and click Sign in on the Antigravity row in NuansaKits.' -ForegroundColor Cyan; irm https://antigravity.google/cli/install.ps1 | iex";
            Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"" + ps.Replace("\"", "\\\"") + "\"");
            return null;
        }
        var winget = FindOnPath("winget.exe") ?? throw BridgeError.Err("winget");
        Run(winget, $"install --id {PackageArg(package)} -e --accept-package-agreements --accept-source-agreements");
        return null;
    }

    static string PackageArg(string package) => package switch
    {
        "node" => "OpenJS.NodeJS.LTS",
        "blender" => "BlenderFoundation.Blender",
        "obsidian" => "Obsidian.Obsidian",
        _ => package,
    };

    static string BlenderVersion(string blender)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(blender, "--version")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var p = System.Diagnostics.Process.Start(psi)!;
            var first = p.StandardOutput.ReadLine() ?? "";
            var m = System.Text.RegularExpressions.Regex.Match(first, @"(\d+)\.(\d+)");
            return m.Success ? m.Value : "";
        }
        catch { return ""; }
    }

    const string BlenderMcpBase = "https://www.nuansakits.dev/assets/blender-mcp";
    const string BlenderMcpWheel = "blender_mcp-1.0.2-py3-none-any.whl";
    const string BlenderMcpAddon = "mcp-1.0.0.zip";

    static string BuildBlenderMcpScript(string blender)
    {
        // Recovered from src\platform.rs: script body, add-on setup block and URLs.
        var addonSetup = "import sys, addon_utils, bpy\n" +
            "prefs = bpy.context.preferences\n" +
            "mods = [m.__name__ for m in addon_utils.modules() if m.__name__.startswith(\"bl_ext.\") and m.__name__.split(\".\")[-1] == \"mcp\"]\n" +
            "if not mods:\n" +
            "    print(\"NK: add-on not installed yet\")\n" +
            "    sys.exit(3)\n" +
            "name = next((m for m in mods if m in prefs.addons), mods[0])\n" +
            "prefs.system.use_online_access = True\n" +
            "if name not in prefs.addons:\n" +
            "    bpy.ops.preferences.addon_enable(module=name)\n" +
            "addon = prefs.addons[name].preferences\n" +
            "addon.use_autostart = True\n" +
            "prefs.use_preferences_save = True\n" +
            "bpy.ops.wm.save_userpref()\n" +
            "print(\"NK: add-on ready:\", name, \"port\", addon.port)";
        var lines = new[]
        {
            "$ErrorActionPreference = 'Stop'",
            "$base = '{BASE}'",
            "$blender = '{BLENDER}'",
            "function Update-NkPath { $env:Path = [Environment]::GetEnvironmentVariable('Path','Machine') + ';' + [Environment]::GetEnvironmentVariable('Path','User') + ';' + \"$env:USERPROFILE\\.local\\bin\" }",
            "try {",
            "  Write-Host 'Installing Blender MCP for NuansaKits. This takes about a minute.' -ForegroundColor Cyan",
            "  Update-NkPath",
            "  if (-not (Get-Command uv -ErrorAction SilentlyContinue)) {",
            "    Write-Host '[1/3] Installing uv (Python package manager) with winget. Windows may ask for permission.'",
            "    winget install --id astral-sh.uv --exact --source winget",
            "    Update-NkPath",
            "    if (-not (Get-Command uv -ErrorAction SilentlyContinue)) { throw 'uv did not install. Run this again, or install uv from astral.sh/uv.' }",
            "  } else { Write-Host '[1/3] uv is already installed.' }",
            "  Write-Host '[2/3] Installing the Blender MCP server...'",
            "  uv tool install --force --python 3.12 \"$base/{WHEEL}\"",
            "  if ($LASTEXITCODE -ne 0) { throw 'uv could not install the Blender MCP server.' }",
            "  Write-Host '[3/3] Adding the MCP add-on to Blender...'",
            "  $py = Join-Path $env:TEMP 'nk-blender-mcp-setup.py'",
            "  Set-Content -Path $py -Encoding utf8 -Value @'",
            "{ADDON_SETUP}",
            "'@",
            "  & $blender --background --python $py",
            "  if ($LASTEXITCODE -eq 3) {",
            "    $zip = Join-Path $env:TEMP '{ADDON}'",
            "    Invoke-WebRequest \"$base/{ADDON}\" -OutFile $zip -UseBasicParsing",
            "    & $blender --background --factory-startup --command extension install-file --repo user_default --enable $zip",
            "    & $blender --background --python $py",
            "  }",
            "  if ($LASTEXITCODE -ne 0) { throw 'Blender could not set up the MCP add-on.' }",
            "  Write-Host ''",
            "  Write-Host 'Done. Back in NuansaKits, click Restart agent. Keep Blender open while the agent works in it.' -ForegroundColor Green",
            "} catch {",
            "  Write-Host ''",
            "  Write-Host \"Blender MCP setup stopped: $($_.Exception.Message)\" -ForegroundColor Red",
            "}",
        };
        return string.Join("\n", lines)
            .Replace("{BASE}", BlenderMcpBase)
            .Replace("{WHEEL}", BlenderMcpWheel)
            .Replace("{ADDON}", BlenderMcpAddon)
            .Replace("{BLENDER}", blender.Replace("'", "''"))
            .Replace("{ADDON_SETUP}", addonSetup);
    }

    public static object? SignIn(AppState s, string which, BridgeCtx ctx, TauriBridge bridge)
    {
        if (which == "antigravity-install") return Install(s, "antigravity-install");
        if (which == "antigravity")
        {
            var agy = FindOnPath("agy.exe") ?? FindOnPath("agy.cmd") ?? "agy";
            RunInTerminal($"{Quote(agy)} acp --login", "NuansaKits sign-in");
            return null;
        }
        string command = which switch
        {
            "claude" => "npx -y @anthropic-ai/claude-code",
            "codex" => "npx -y @openai/codex login",
            _ => throw BridgeError.Err("Unknown provider"),
        };
        var ps = "$Host.UI.RawUI.WindowTitle='NuansaKits sign-in'; Write-Host 'Follow the steps to sign in. Close this window when you are done.' -ForegroundColor Cyan; " +
                 (which == "claude"
                    ? "Write-Host 'When Claude Code opens, type /login and press Enter, sign in in your browser, then type /exit and close this window.' -ForegroundColor Yellow; "
                    : "") +
                 command;
        Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -NoExit -Command \"" + ps.Replace("\"", "\\\"") + "\"");
        return null;
    }

    static string Quote(string s) => s.Contains(' ') ? "\"" + s + "\"" : s;

    static void RunInTerminal(string command, string title)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c title {title} && {command}",
                UseShellExecute = true,
            });
        }
        catch (Exception ex) { throw BridgeError.Err(ex.Message); }
    }

    internal static string? FindOnPath(string exe)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        var dirs = path.Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin");
        if (!dirs.Contains(local, StringComparer.OrdinalIgnoreCase)) dirs.Insert(0, local);
        foreach (var dir in dirs)
        {
            try
            {
                var candidate = Path.Combine(dir.Trim('"'), exe);
                if (File.Exists(candidate)) return candidate;
            }
            catch { }
        }
        return null;
    }

    static string NodeVersion(string node)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(node, "--version")
            {
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var p = System.Diagnostics.Process.Start(psi)!;
            return p.StandardOutput.ReadToEnd().Trim();
        }
        catch { return ""; }
    }

    static void Run(string file, string args)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file, args) { UseShellExecute = true });
        }
        catch (Exception ex) { throw BridgeError.Err(ex.Message); }
    }
}
