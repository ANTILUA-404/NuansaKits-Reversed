using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace NkHost;

/// <summary>
/// Roblox Studio MCP bridge (`src\studio.rs`). The desktop app talks JSON-RPC to
/// the StudioMCP helper installed by Studio (`%LOCALAPPDATA%\Roblox\mcp.bat`),
/// which proxies into the open Studio place. Tools observed in the binary and in
/// `%LOCALAPPDATA%\StudioMCP\tools-cache.json`.
/// </summary>
public static class Studio
{
    public static StudioClient? Active { get; private set; }

    public static object Connect(AppState s, BridgeCtx ctx, TauriBridge bridge)
    {
        var mcp = Json.Str(s.Settings, "studioMcpPath",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "mcp.bat"));
        if (!File.Exists(mcp))
            throw BridgeError.Err("StudioMCP was not found. Install Roblox Studio and open a place.");
        if (Active != null)
            return new JsonObject { ["tools"] = ToolArray(Active.ToolNames), ["connected"] = true };
        var client = new StudioClient(mcp, (evt, payload) => bridge.Send(evt, payload));
        if (!client.Start())
            throw BridgeError.Err("Found. Open a place in Studio to connect.");
        Active = client;
        var target = StoredTarget(s);
        if (target != null) Active.SetTarget(Json.Str(target, "id"), Json.Str(target, "name"));
        return new JsonObject { ["tools"] = ToolArray(Active.ToolNames), ["connected"] = true };
    }

    static JsonArray ToolArray(IEnumerable<string> names)
    {
        var arr = new JsonArray();
        foreach (var n in names) arr.Add(n);
        return arr;
    }

    public static object? Disconnect(AppState s)
    {
        Active?.Dispose();
        Active = null;
        return null;
    }

    public static object? Call(AppState s, string name, JsonNode? args, bool raw)
    {
        if (Active == null) throw BridgeError.Err("No Studio place is open. Pick a Studio place in the title bar first.");
        var result = Active.Call(name, args);
        if (raw) return result;
        return result;
    }

    public static object? SetTarget(AppState s, string id, string name)
    {
        // Studio target is runtime state in the original (not a settings key), so keep
        // it in a sidecar file to preserve the exact 40-key settings schema.
        var path = Path.Combine(s.SettingsDir, "studio-target.json");
        var obj = new JsonObject { ["id"] = id, ["name"] = name };
        File.WriteAllText(path, obj.ToJsonString(), new UTF8Encoding(false));
        if (Active != null && id.Length > 0) Active.SetTarget(id, name);
        return null;
    }

    public static JsonObject? StoredTarget(AppState s)
    {
        var path = Path.Combine(s.SettingsDir, "studio-target.json");
        if (!File.Exists(path)) return null;
        try { return JsonNode.Parse(File.ReadAllText(path)) as JsonObject; }
        catch { return null; }
    }
}

public sealed class StudioClient : IDisposable
{
    readonly string command;
    readonly Action<string, object?> emit;
    Process? proc;
    int nextId = 1;
    readonly Dictionary<int, TaskCompletionSource<JsonNode?>> pending = new();
    readonly object gate = new();
    public List<string> ToolNames { get; } = new();
    public string TargetId { get; private set; } = "";
    public string TargetName { get; private set; } = "";
    public string PlaceName { get; private set; } = "";

    public StudioClient(string command, Action<string, object?> emit)
    {
        this.command = command;
        this.emit = emit;
    }

    public bool Start()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = $"/c \"{command}\"",
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            proc = Process.Start(psi) ?? throw new InvalidOperationException("StudioMCP did not start");
            proc.OutputDataReceived += (_, e) => { if (e.Data != null) OnLine(e.Data); };
            proc.ErrorDataReceived += (_, e) => { if (e.Data != null) Log.Write("studio", e.Data); };
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            var init = Rpc("initialize", new JsonObject
            {
                ["protocolVersion"] = "2025-06-18",
                ["capabilities"] = new JsonObject(),
                ["clientInfo"] = new JsonObject { ["name"] = "nuansakits", ["version"] = "0.2.36" },
            }, 20000);
            if (init == null) return false;
            Send(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" });
            RefreshTools();
            StartWatching();
            return true;
        }
        catch (Exception ex)
        {
            Log.Write("studio", "start failed: " + ex.Message);
            return false;
        }
    }

    void StartWatching()
    {
        _ = Task.Run(async () =>
        {
            while (proc != null && !proc.HasExited)
            {
                try
                {
                    var studios = CallJson("list_roblox_studios", new JsonObject { });
                    var arr = studios?["studios"] as JsonArray;
                    var connected = arr is { Count: > 0 };
                    if (connected && TargetId.Length == 0)
                    {
                        if (arr![0] is JsonObject first)
                        {
                            TargetId = Json.Str(first, "id");
                            TargetName = Json.Str(first, "name");
                            PlaceName = TargetName;
                        }
                    }
                    emit("studio://status", new JsonObject { ["connected"] = connected, ["target"] = TargetName });
                }
                catch { }
                await Task.Delay(3000);
            }
        });
    }

    public void RefreshTools()
    {
        try
        {
            var tools = Rpc("tools/list", new JsonObject(), 15000);
            ToolNames.Clear();
            if (tools?["tools"] is JsonArray arr)
                foreach (var t in arr)
                    if (t is JsonObject to) ToolNames.Add(Json.Str(to, "name"));
        }
        catch (Exception ex) { Log.Write("studio", "tools/list failed: " + ex.Message); }
    }

    public void SetTarget(string id, string name)
    {
        TargetId = id;
        TargetName = name;
        if (name.Length > 0) PlaceName = name;
    }

    public JsonNode? Call(string name, JsonNode? args)
    {
        var payload = new JsonObject
        {
            ["name"] = name,
            ["arguments"] = args?.DeepClone() ?? new JsonObject(),
        };
        if (TargetId.Length > 0) payload["arguments"]!["studioId"] = TargetId;
        return Rpc("tools/call", payload, 120000);
    }

    public JsonObject? CallJson(string name, JsonObject args)
    {
        var result = Call(name, args);
        if (result?["content"] is JsonArray content && content.Count > 0 && content[0] is JsonObject first)
        {
            if (Json.Str(first, "type") == "text" && first["text"] is JsonValue tv && tv.TryGetValue<string>(out var text))
            {
                try { return JsonNode.Parse(text) as JsonObject; } catch { }
            }
        }
        return result as JsonObject;
    }

    JsonNode? Rpc(string method, JsonObject @params, int timeoutMs)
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
            throw BridgeError.Err($"{method} timed out");
        }
        var reply = tcs.Task.Result;
        if (reply?["error"] is JsonObject err)
            throw BridgeError.Err(Json.Str(err, "message", "Studio error"));
        return reply?["result"]?.DeepClone();
    }

    void Send(JsonObject msg)
    {
        if (proc == null || proc.HasExited) throw BridgeError.Err("StudioMCP is not running");
        lock (gate)
        {
            proc.StandardInput.WriteLine(msg.ToJsonString());
            proc.StandardInput.Flush();
        }
    }

    void OnLine(string line)
    {
        if (line.Length == 0) return;
        JsonObject? msg;
        try { msg = JsonNode.Parse(line) as JsonObject; }
        catch { Log.Write("studio", line); return; }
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
        }
        else if (msg["method"] is JsonValue mv && mv.TryGetValue<string>(out var method))
        {
            // Studio MCP pushes tool notifications; forward as agent log lines.
            emit("agent://log", new JsonObject { ["line"] = method, ["payload"] = msg["params"]?.DeepClone() });
        }
    }

    public void Dispose()
    {
        try
        {
            if (proc is { HasExited: false })
            {
                proc.StandardInput.Close();
                if (!proc.WaitForExit(1500)) proc.Kill(true);
            }
        }
        catch { }
        proc = null;
    }
}
