using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
namespace NkHost;
/// <summary>Agent launcher selection. Commands recovered from the binary:
/// `npx -y @anthropic-ai/claude-code`, `npx -y @openai/codex login`,
/// `agy acp --login`, `@agentclientprotocol/claude-agent-acp`,
/// `@agentclientprotocol/codex-acp@2.6.0`, plus a user-supplied command.
/// </summary>
public sealed class Launcher
{
    public string FileName { get; init; } = "";
    public List<string> Args { get; init; } = new();
    public string Label { get; init; } = "";
    public static Launcher? For(string agent, AppState s)
    {
        switch (agent)
        {
            case "claude":
                return Npx("@agentclientprotocol/claude-agent-acp", "Claude Code");
            case "codex":
                return Npx("@agentclientprotocol/codex-acp@2.6.0", "Codex");
            case "antigravity":
                return new Launcher { FileName = "agy", Args = { "acp" }, Label = "Antigravity" };
            case "custom":
            {
                var command = Json.Str(s.Settings, "customAgentCommand");
                if (command.Length == 0) return null;
                var args = SplitArgs(Json.Str(s.Settings, "customAgentArgs"));
                return new Launcher { FileName = command, Args = args, Label = "Custom agent" };
            }
            case "api":
                return null;
            default:
                return Npx("@agentclientprotocol/claude-agent-acp", "Claude Code");
        }
    }
    static Launcher Npx(string pkg, string label)
    {
        var npx = Setup.FindOnPath("npx.cmd") ?? Setup.FindOnPath("npx.exe") ?? "npx";
        return new Launcher { FileName = npx, Args = { "-y", pkg }, Label = label };
    }
    /// <summary>Splits a command line the way a shell would for quoting, but without
    /// invoking the shell: `"C:\path with spaces\foo.mjs" --flag` becomes two args.</summary>
    public static List<string> SplitArgs(string line)
    {
        var args = new List<string>();
        if (string.IsNullOrWhiteSpace(line)) return args;
        var current = new System.Text.StringBuilder();
        bool quoted = false, single = false, has = false;
        foreach (var ch in line)
        {
            if (ch == '"' && !single) { quoted = !quoted; has = true; continue; }
            if (ch == '\'' && !quoted) { single = !single; has = true; continue; }
            if (char.IsWhiteSpace(ch) && !quoted && !single)
            {
                if (has) { args.Add(current.ToString()); current.Clear(); has = false; }
                continue;
            }
            current.Append(ch);
            has = true;
        }
        if (has) args.Add(current.ToString());
        return args;
    }
}
/// <summary>
/// JSON-RPC over stdio ACP client. Each request blocks the calling thread with a
/// timeout; updates arrive on the read loop and are raised as events, matching the
/// Rust `src\rpc.rs` behaviour (line-delimited JSON, "` timed out after `",
/// "` has no stdin/stdout/stderr`").
/// </summary>
public sealed class AcpClient : IDisposable
{
    readonly Launcher launcher;
    readonly TauriBridge bridge;
    Process? proc;
    int nextId = 1;
    readonly Dictionary<int, TaskCompletionSource<JsonNode?>> pending = new();
    readonly Dictionary<string, TaskCompletionSource<JsonNode?>> permissions = new();
    readonly object gate = new();
    public event Action<string, JsonObject>? OnUpdate;
    public string? LastError { get; private set; }
    public string? AgentName { get; private set; }
    public string? AgentVersion { get; private set; }
    public bool LoadSessionCapability { get; private set; }
    public Func<string, JsonObject, string?>? PermissionDecider { get; set; }
    public AcpClient(Launcher launcher, TauriBridge bridge)
    {
        this.launcher = launcher;
        this.bridge = bridge;
    }
    public bool Start()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = launcher.FileName,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var arg in launcher.Args) psi.ArgumentList.Add(arg);
            proc = Process.Start(psi);
            if (proc == null) throw new InvalidOperationException("process did not start");
            proc.OutputDataReceived += (_, e) => { if (e.Data != null) OnLine(e.Data); };
            proc.ErrorDataReceived += (_, e) =>
            {
                if (e.Data == null) return;
                Log.Write("agent", e.Data);
                bridge.Send("agent://log", new JsonObject { ["line"] = e.Data });
            };
            proc.EnableRaisingEvents = true;
            proc.Exited += (_, _) =>
            {
                var tail = proc?.ExitCode ?? -1;
                bridge.Send("agent://status", new JsonObject
                {
                    ["state"] = "stopped",
                    ["message"] = $"Agent process exited: {tail}",
                });
            };
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();
            var init = Request("initialize", new JsonObject
            {
                ["protocolVersion"] = 1,
                ["clientCapabilities"] = new JsonObject
                {
                    ["fs"] = new JsonObject { ["readTextFile"] = true, ["writeTextFile"] = true },
                    ["terminal"] = true,
                },
                ["agentCapabilities"] = new JsonObject(),
            }, 90000);
            if (init == null) return false;
            if (init["agentInfo"] is JsonObject info)
            {
                AgentName = Json.Str(info, "name", launcher.Label);
                AgentVersion = Json.Str(info, "version");
            }
            LoadSessionCapability = init["agentCapabilities"] is JsonObject caps && Json.Bool(caps, "loadSession");
            Notify("notifications/initialized", new JsonObject());
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            Log.Write("agent", "start failed: " + ex.Message);
            return false;
        }
    }
    public JsonNode? Request(string method, JsonObject @params, int timeoutMs)
    {
        int id;
        TaskCompletionSource<JsonNode?> tcs;
        lock (gate)
        {
            id = nextId++;
            tcs = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
            pending[id] = tcs;
        }
        Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = @params });
        if (!tcs.Task.Wait(timeoutMs))
        {
            lock (gate) pending.Remove(id);
            throw BridgeError.Err($"{method} timed out after {timeoutMs / 1000}s");
        }
        var reply = tcs.Task.Result;
        if (reply == null) return null;
        if (reply["error"] is JsonObject err)
            throw BridgeError.Err(Json.Str(err, "message", "Unknown error"));
        return reply["result"]?.DeepClone();
    }
    public void Notify(string method, JsonObject @params) =>
        Send(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = @params });
    public void RespondPermission(string key, string? optionId)
    {
        TaskCompletionSource<JsonNode?>? tcs;
        lock (gate)
        {
            permissions.TryGetValue(key, out tcs);
            permissions.Remove(key);
        }
        if (tcs == null) return;
        tcs.TrySetResult(new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = key,
            ["result"] = optionId == null
                ? new JsonObject { ["outcome"] = new JsonObject { ["outcome"] = "cancelled" } }
                : new JsonObject
                {
                    ["outcome"] = new JsonObject
                    {
                        ["outcome"] = "selected",
                        ["optionId"] = optionId,
                    },
                },
        });
    }
    void Send(JsonObject msg)
    {
        if (proc == null || proc.HasExited) throw BridgeError.Err("Agent process is not running");
        lock (gate)
        {
            proc.StandardInput.WriteLine(msg.ToJsonString());
            proc.StandardInput.Flush();
        }
    }
    void OnLine(string line)
    {
        if (line.Trim().Length == 0) return;
        JsonObject? msg;
        try { msg = JsonNode.Parse(line) as JsonObject; }
        catch { Log.Write("agent", line); return; }
        if (msg == null) return;
        if (msg["id"] is JsonValue idv && idv.TryGetValue<int>(out var id))
        {
            TaskCompletionSource<JsonNode?>? tcs;
            lock (gate)
            {
                pending.TryGetValue(id, out tcs);
                pending.Remove(id);
            }
            tcs?.TrySetResult(msg);
            return;
        }
        var method = Json.Str(msg, "method");
        if (method.Length == 0) return;
        var @params = msg["params"] as JsonObject ?? new JsonObject();
        switch (method)
        {
            case "session/update":
            {
                var sessionId = Json.Str(@params, "sessionId");
                if (@params["update"] is JsonObject update)
                    OnUpdate?.Invoke(sessionId, update);
                break;
            }
            case "session/request_permission":
            {
                var key = msg["id"]?.ToString() ?? Guid.NewGuid().ToString();
                var sessionId = Json.Str(@params, "sessionId");
                var call = @params["toolCall"] as JsonObject ?? new JsonObject();
                var options = @params["options"] as JsonArray ?? new JsonArray();
                var autoOption = PermissionDecider?.Invoke(sessionId, call);
                if (autoOption != null)
                {
                    var allow = SelectOption(options, autoOption);
                    Send(new JsonObject
                    {
                        ["jsonrpc"] = "2.0",
                        ["id"] = msg["id"]?.DeepClone(),
                        ["result"] = new JsonObject
                        {
                            ["outcome"] = new JsonObject { ["outcome"] = "selected", ["optionId"] = allow },
                        },
                    });
                    break;
                }
                bridge.Send("agent://permission", new JsonObject
                {
                    ["sessionId"] = sessionId,
                    ["key"] = key,
                    ["toolCall"] = call.DeepClone(),
                    ["options"] = options.DeepClone(),
                });
                TaskCompletionSource<JsonNode?> tcs;
                lock (gate)
                {
                    tcs = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
                    permissions[key] = tcs;
                }
                _ = Task.Run(() =>
                {
                    if (!tcs.Task.Wait(TimeSpan.FromMinutes(10))) RespondPermission(key, null);
                    else if (tcs.Task.Result is JsonObject reply) Send(reply);
                });
                break;
            }
            case "fs/read_text_file":
            {
                var path = Json.Str(@params, "path");
                JsonObject result;
                try
                {
                    var work = Commands.WorkDir(WindowState);
                    var full = Path.GetFullPath(path);
                    if (!full.StartsWith(Path.GetFullPath(work), StringComparison.OrdinalIgnoreCase))
                        throw new IOException($"{path} is outside the NuansaKits workspace");
                    var lines = File.ReadAllLines(full);
                    var start = (int)Json.Long(@params, "line", 1);
                    var take = (int)Json.Long(@params, "limit", 2000);
                    var slice = lines.Skip(Math.Max(0, start - 1)).Take(take)
                        .Select((t, i) => $"{start + i}: {t}");
                    result = new JsonObject { ["content"] = string.Join("\n", slice) };
                }
                catch (Exception ex)
                {
                    Send(new JsonObject
                    {
                        ["jsonrpc"] = "2.0",
                        ["id"] = msg["id"]?.DeepClone(),
                        ["error"] = new JsonObject { ["code"] = -32000, ["message"] = ex.Message },
                    });
                    break;
                }
                Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = msg["id"]?.DeepClone(), ["result"] = result });
                break;
            }
            case "fs/write_text_file":
            {
                var path = Json.Str(@params, "path");
                var content = Json.Str(@params, "content");
                try
                {
                    var work = Path.GetFullPath(Commands.WorkDir(WindowState));
                    var full = Path.GetFullPath(path);
                    if (!full.StartsWith(work, StringComparison.OrdinalIgnoreCase))
                        throw new IOException($"{path} is outside the NuansaKits workspace");
                    Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                    File.WriteAllText(full, content);
                    Send(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = msg["id"]?.DeepClone(), ["result"] = new JsonObject() });
                }
                catch (Exception ex)
                {
                    Send(new JsonObject
                    {
                        ["jsonrpc"] = "2.0",
                        ["id"] = msg["id"]?.DeepClone(),
                        ["error"] = new JsonObject { ["code"] = -32000, ["message"] = ex.Message },
                    });
                }
                break;
            }
            default:
                if (msg.ContainsKey("id"))
                {
                    Send(new JsonObject
                    {
                        ["jsonrpc"] = "2.0",
                        ["id"] = msg["id"]?.DeepClone(),
                        ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Method not supported by NuansaKits" },
                    });
                }
                break;
        }
    }
    static string SelectOption(JsonArray options, string fallback)
    {
        foreach (var node in options)
        {
            if (node is not JsonObject o) continue;
            var id = Json.Str(o, "optionId");
            if (id == fallback) return id;
            var kind = Json.Str(o, "kind");
            if (kind == "allow_once" || kind == "allow_always") return id;
        }
        return fallback;
    }
    static AppState WindowState => ProgramState.Current;
    public void Dispose()
    {
        try
        {
            if (proc is { HasExited: false })
            {
                proc.StandardInput.Close();
                if (!proc.WaitForExit(2000)) proc.Kill(true);
            }
        }
        catch { }
        proc = null;
    }
}
public static class ProgramState
{
    public static AppState Current { get; set; } = new();
}
