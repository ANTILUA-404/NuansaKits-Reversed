using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace NkHost;

/// <summary>
/// The agent runtime (`src\agent.rs` + `src\rpc.rs` + `src\providers.rs`).
///
/// Two transports exist and both are recovered:
///   1. ACP over stdio — `initialize`, `session/new`, `session/prompt`,
///      `session/load`, `session/cancel`, `session/set_mode`, `session/set_model`,
///      `session/set_config_option`, plus `authenticate` and
///      `session/request_permission`. Agents: @agentclientprotocol/claude-agent-acp,
///      @agentclientprotocol/codex-acp@2.6.0, Antigravity `acp --login agy`.
///   2. Direct HTTP — OpenAI-compatible `/v1/chat/completions` streaming, used when
///      `settings.agent == "api"` with a provider from `settings.providers`.
///
/// Every update is forwarded to the webview through `agent://update`,
/// `agent://log`, `agent://status`, `agent://permission` and
/// `agent://permission-auto`, exactly as the React store consumes them.
/// </summary>
public static partial class Agent
{
    static readonly Dictionary<string, Session> Sessions = new();
    static readonly object Gate = new();
    static AcpClient? Acp;
    static string AgentState = "stopped";

    public static string State => AgentState;

    sealed class Session
    {
        public string Id = "";
        public string ThreadId = "";
        public string? Model;
        public string? Mode;
        public JsonObject? Config;
        public readonly List<(string Role, string Text)> History = new();
    }

    // ---- lifecycle ----------------------------------------------------------

    public static object Start(AppState s, BridgeCtx ctx, TauriBridge bridge)
    {
        var agent = Json.Str(s.Settings, "agent", "claude");
        if (Acp != null) { Acp.Dispose(); Acp = null; }
        if (agent == "api" || agent == "nuansa")
        {
            var label = agent == "nuansa" ? "Nuansa Router" : "NuansaKits API";
            Acp = null;
            lock (Gate) Sessions.Clear();
            SetState(bridge, "starting", "Connecting MCP servers\u2026");
            Workspace.Seed(s);
            Workspace.SyncSkills(s);
            SetState(bridge, "ready", $"{label} ready");
            return new JsonObject
            {
                ["name"] = label,
                ["cwd"] = Commands.WorkDir(s),
                ["native"] = false,
                ["loadSession"] = false,
                ["version"] = "",
            };
        }
        var launcher = Launcher.For(agent, s);
        if (launcher == null) throw BridgeError.Err($"No agent command configured. Set one in Settings → Agent.");

        SetState(bridge, "starting", $"\nLaunching {launcher.Label}\u2026");
        var client = new AcpClient(launcher, bridge);
        if (!client.Start())
        {
            SetState(bridge, "stopped", "");
            throw BridgeError.Err(client.LastError ?? $"{launcher.Label} did not start");
        }
        Acp = client;
        client.PermissionDecider = (sessionId, toolCall) => DecidePermission(s, sessionId, toolCall, bridge);
        client.OnUpdate += (sessionId, update) =>
        {
            Session? session;
            lock (Gate) Sessions.TryGetValue(sessionId, out session);
            var msg = new JsonObject
            {
                ["sessionId"] = sessionId,
                ["update"] = update.DeepClone(),
            };
            Update(session, msg, bridge);
        };
        SetState(bridge, "ready", $"{client.AgentName ?? launcher.Label} ready");
        Workspace.Seed(s);
        Workspace.SyncSkills(s);
        return new JsonObject
        {
            ["name"] = client.AgentName ?? launcher.Label,
            ["cwd"] = Commands.WorkDir(s),
            ["native"] = agent == "claude",
            ["loadSession"] = client.LoadSessionCapability,
            ["version"] = client.AgentVersion ?? "",
        };
    }

    public static object? Stop(AppState s)
    {
        Acp?.Dispose();
        Acp = null;
        lock (Gate) Sessions.Clear();
        AgentState = "stopped";
        return null;
    }

    static void SetState(TauriBridge bridge, string state, string message)
    {
        AgentState = state;
        bridge.Send("agent://status", new JsonObject { ["state"] = state, ["message"] = message });
    }

    static void Update(Session? session, JsonObject msg, TauriBridge bridge)
    {
        var update = msg["update"] as JsonObject ?? new JsonObject();
        var kind = Json.Str(update, "sessionUpdate");
        bridge.Send("agent://update", msg);
        switch (kind)
        {
            case "agent_message_chunk":
            case "agent_thought_chunk":
            case "available_commands_update":
            case "usage_update":
            case "current_mode_update":
            case "config_options_update":
            case "config_option_update":
            case "tool_call":
            case "tool_call_update":
                break;
            case "nk_compacted":
                break;
        }
    }

    // ---- session plumbing ---------------------------------------------------

    public static object NewSession(AppState s, JsonObject args)
    {
        var agent = Json.Str(s.Settings, "agent", "claude");
        if (agent == "api" || agent == "nuansa")
        {
            var sid = "nk-" + Guid.NewGuid().ToString();
            var apiModels = new JsonArray();
            foreach (var m in ApiAgent.DefaultModels)
                apiModels.Add(new JsonObject { ["id"] = m, ["name"] = m, ["context"] = 200000, ["enabled"] = true });
            if (agent == "api" && s.Settings["providers"] is JsonArray providers)
            {
                apiModels = new JsonArray();
                foreach (var p in providers.OfType<JsonObject>())
                {
                    if (!Json.Bool(p, "enabled", true)) continue;
                    foreach (var m in (p["apiModels"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
                    {
                        if (!Json.Bool(m, "enabled", true)) continue;
                        apiModels.Add(new JsonObject
                        {
                            ["id"] = Json.Str(m, "id"),
                            ["name"] = Json.Str(m, "name", Json.Str(m, "id")),
                            ["context"] = Json.Long(m, "context"),
                            ["enabled"] = true,
                        });
                    }
                }
                if (apiModels.Count == 0)
                    apiModels.Add(new JsonObject { ["id"] = "default", ["name"] = "default", ["context"] = 0, ["enabled"] = true });
            }
            var currentModel = Json.Str(s.Settings, "apiModel");
            if (currentModel.Length == 0 && apiModels.Count > 0 && apiModels[0] is JsonObject firstM)
                currentModel = Json.Str(firstM, "id");
            lock (Gate) Sessions[sid] = new Session { Id = sid, ThreadId = Json.Str(args, "threadId") };
            var options = new JsonArray
            {
                new JsonObject { ["id"] = "reasoning_effort", ["name"] = "Effort", ["category"] = "effort", ["currentValue"] = "medium", ["options"] = new JsonArray(
                    new JsonObject { ["value"] = "low", ["name"] = "Low" },
                    new JsonObject { ["value"] = "medium", ["name"] = "Medium" },
                    new JsonObject { ["value"] = "high", ["name"] = "High" }) },
            };
            if (apiModels.Count <= 1 && currentModel.Length > 0)
            {
                options.Insert(0, new JsonObject
                {
                    ["id"] = "model",
                    ["name"] = "Model",
                    ["category"] = "model",
                    ["currentValue"] = currentModel,
                    ["options"] = new JsonArray(new JsonObject { ["value"] = currentModel, ["name"] = currentModel }),
                });
            }
            return new JsonObject
            {
                ["sessionId"] = sid,
                ["modes"] = new JsonObject
                {
                    ["currentModeId"] = "agent",
                    ["availableModes"] = new JsonArray(new JsonObject { ["id"] = "agent", ["name"] = "Agent" }),
                },
                ["configOptions"] = options,
                ["commands"] = new JsonArray(),
            };
        }
        var client = Acp ?? throw BridgeError.Err("Agent process is not running");
        var cwd = Commands.WorkDir(s);
        Directory.CreateDirectory(cwd);
        var req = new JsonObject
        {
            ["cwd"] = cwd,
            ["mcpServers"] = McpServersFor(s),
            ["clientCapabilities"] = new JsonObject
            {
                ["fs"] = new JsonObject { ["readTextFile"] = true, ["writeTextFile"] = true },
                ["terminal"] = true,
            },
        };
        var result = client.Request("session/new", req, 60000) as JsonObject
            ?? throw BridgeError.Err("Agent returned no sessionId");
        var sessionId = Json.Str(result, "sessionId");
        if (sessionId.Length == 0) throw BridgeError.Err("Agent returned no sessionId");
        var session = new Session { Id = sessionId, ThreadId = Json.Str(args, "threadId") };
        if (result["models"] is JsonArray models && models.Count > 0 && models[0] is JsonObject mo)
        {
            session.Config = new JsonObject { ["models"] = models.DeepClone(), ["modes"] = result["modes"]?.DeepClone() };
        }
        lock (Gate) Sessions[sessionId] = session;
        return new JsonObject
        {
            ["sessionId"] = sessionId,
            ["modes"] = result["modes"]?.DeepClone(),
            ["models"] = result["models"]?.DeepClone(),
            ["configOptions"] = result["configOptions"]?.DeepClone(),
            ["commands"] = result["availableCommands"]?.DeepClone(),
        };
    }

    public static object LoadSession(AppState s, string sessionId)
    {
        var client = Acp ?? throw BridgeError.Err("Agent process is not running");
        var result = client.Request("session/load", new JsonObject
        {
            ["sessionId"] = sessionId,
            ["cwd"] = Commands.WorkDir(s),
            ["mcpServers"] = McpServersFor(s),
        }, 60000);
        if (result == null) throw BridgeError.Err("This agent cannot resume sessions");
        lock (Gate) Sessions[sessionId] = new Session { Id = sessionId };
        return new JsonObject { ["sessionId"] = sessionId, ["resumed"] = true };
    }

    public static object? Cancel(AppState s, string sessionId)
    {
        Acp?.Notify("session/cancel", new JsonObject { ["sessionId"] = sessionId });
        return null;
    }

    public static object? Permission(AppState s, string key, string? optionId)
    {
        Acp?.RespondPermission(key, optionId);
        return null;
    }

    public static object? SetMode(AppState s, string sessionId, string modeId)
    {
        Acp?.Request("session/set_mode", new JsonObject { ["sessionId"] = sessionId, ["modeId"] = modeId }, 20000);
        lock (Gate)
            if (Sessions.TryGetValue(sessionId, out var session)) session.Mode = modeId;
        return null;
    }

    public static object? SetModel(AppState s, string sessionId, string modelId)
    {
        var agent = Json.Str(s.Settings, "agent", "claude");
        if (agent == "api" || agent == "nuansa")
        {
            ApiAgent.SetSessionModel(sessionId, modelId);
            lock (Gate)
                if (Sessions.TryGetValue(sessionId, out var session)) session.Model = modelId;
            return null;
        }
        Acp?.Request("session/set_model", new JsonObject { ["sessionId"] = sessionId, ["modelId"] = modelId }, 20000);
        lock (Gate)
            if (Sessions.TryGetValue(sessionId, out var session)) session.Model = modelId;
        return null;
    }

    public static object? SetConfig(AppState s, string sessionId, string configId, JsonNode? value)
    {
        var agent = Json.Str(s.Settings, "agent", "claude");
        if (agent == "api" || agent == "nuansa")
        {
            var textValue = value is JsonValue jv && jv.TryGetValue<string>(out var sv) ? sv : value?.ToJsonString() ?? "";
            if (configId == "model") ApiAgent.SetSessionModel(sessionId, textValue);
            else if (configId == "reasoning_effort") ApiAgent.SetEffort(sessionId, textValue);
            return new JsonArray
            {
                new JsonObject
                {
                    ["id"] = configId,
                    ["name"] = configId == "model" ? "Model" : "Effort",
                    ["category"] = configId,
                    ["currentValue"] = textValue,
                    ["options"] = new JsonArray(new JsonObject { ["value"] = textValue, ["name"] = textValue }),
                },
            };
        }
        var result = Acp?.Request("session/set_config_option", new JsonObject
        {
            ["sessionId"] = sessionId,
            ["configId"] = configId,
            ["value"] = value?.DeepClone(),
        }, 20000) as JsonObject;
        return result?["configOptions"]?.DeepClone();
    }

    public static object? Compact(AppState s, string sessionId, string focus)
    {
        var text = string.IsNullOrWhiteSpace(focus)
            ? "/compact"
            : $"/compact {focus}";
        return Prompt(s, new JsonObject
        {
            ["sessionId"] = sessionId,
            ["threadId"] = "",
            ["text"] = text,
            ["verify"] = false,
        }, null!, Program.Bridge!);
    }

    // ---- prompting ----------------------------------------------------------

    public static object? Prompt(AppState s, JsonObject args, BridgeCtx ctx, TauriBridge bridge)
    {
        var text = Json.Str(args, "text");
        if (text.Trim().Length == 0) throw BridgeError.Err("Write a prompt first.");
        var sessionId = Json.Str(args, "sessionId");
        var skills = Json.Arr(args, "skills");
        var images = Json.Arr(args, "images");
        var files = Json.Arr(args, "files");
        var threadId = Json.Str(args, "threadId");
        var agentBackend = Json.Str(s.Settings, "agent", "claude");
        var isApi = agentBackend == "api" || agentBackend == "nuansa";
        if (threadId.Length > 0 && bridge != null && !isApi && !text.StartsWith("/compact", StringComparison.Ordinal))
            Checkpoints.BeforeTurn(s, threadId, "Agent turn", bridge);

        if (isApi)
        {
            var apiResult = ApiAgent.Prompt(s, args, bridge);
            if (threadId.Length > 0 && bridge != null) Checkpoints.AfterTurn(s, threadId, bridge);
            AfterTurnCapture(s, threadId, bridge);
            return apiResult;
        }

        var client = Acp ?? throw BridgeError.Err("Agent process is not running");
        if (sessionId.Length == 0)
        {
            var created = (JsonObject)NewSession(s, args)!;
            sessionId = Json.Str(created, "sessionId");
        }

        var prefix = PromptComposer.AttachmentPrefix(s, skills, images, files);
        var userText = prefix.Length > 0 ? prefix + text : text;
        if (Json.Bool(args, "recall"))
        {
            var reload = "- Read the compaction summary above\n- Read this thread's memory file and the memory files of the recent chats listed in <nuansakits_memory> that relate to the current work";
            if (Json.Bool(s.Settings, "obsidianEnabled")) reload += "\n- Read Index.md in the Obsidian vault, then the notes for this place and for the work in progress (search the vault for it)";
            userText = "NuansaKits just compacted this chat: older turns are now a summary, so details may be missing. Before anything else, reload what you need to keep working:\n" + reload +
                "\n\nThen reply with a short recap in the user's language: what this chat is working on, what is done, the decisions and conventions to keep, and the next step. In this turn only read: don't change the Studio place, start a playtest or write notes.\n\n" + userText;
        }
        var prompt = new JsonArray();
        var composed = PromptComposer.Compose(s, userText, skills, null, Json.Bool(args, "verify"), Json.Str(args, "studioName"),
            Json.Str(args, "recap"), Json.Str(args, "studioId"));
        prompt.Add(new JsonObject { ["type"] = "text", ["text"] = composed });
        if (images != null)
        {
            foreach (var img in images)
            {
                string? mime = null, data = null;
                if (img is JsonObject io)
                {
                    mime = Json.Str(io, "mimeType", "image/png");
                    data = Json.Str(io, "data");
                }
                else
                {
                    var path = img is JsonValue iv && iv.TryGetValue<string>(out var pv) ? pv : "";
                    if (path.Length == 0) continue;
                    try
                    {
                        var full = Assets.Resolve(s, path);
                        if (File.Exists(full))
                        {
                            mime = Assets.Mime(full);
                            data = Convert.ToBase64String(File.ReadAllBytes(full));
                        }
                    }
                    catch { }
                }
                if (string.IsNullOrEmpty(data)) continue;
                prompt.Add(new JsonObject
                {
                    ["type"] = "image",
                    ["mimeType"] = mime ?? "image/png",
                    ["data"] = data,
                });
            }
        }
        // Studio tools are exposed through MCP, so the prompt advertises the target
        // place and leaves tool selection to the agent.
        var result = client.Request("session/prompt", new JsonObject
        {
            ["sessionId"] = sessionId,
            ["prompt"] = prompt,
        }, 1800000);

        lock (Gate)
        {
            if (Sessions.TryGetValue(sessionId, out var session))
            {
                session.History.Add(("user", text));
                session.ThreadId = threadId.Length > 0 ? threadId : session.ThreadId;
            }
        }
        if (threadId.Length > 0 && bridge != null) Checkpoints.AfterTurn(s, threadId, bridge);
        AfterTurnCapture(s, threadId, bridge);
        return new JsonObject
        {
            ["sessionId"] = sessionId,
            ["stopReason"] = result?["stopReason"]?.DeepClone() ?? "end_turn",
        };
    }

    public static object? ImprovePrompt(AppState s, string text)
    {
        // `improve_prompt` runs the same agent with the rewrite playbook recovered
        // from the binary (block-014). Keeping it local avoids a second session.
        var prompt = PromptComposer.ImprovePrompt(text);
        return ApiAgent.Complete(s, prompt) ?? text;
    }

    static void AfterTurnCapture(AppState s, string threadId, TauriBridge? bridge)
    {
        if (!Json.Bool(s.Settings, "captureAfterTurn", true)) return;
        var studio = Studio.Active;
        if (studio == null || bridge == null) return;
        try
        {
            var cap = Capture.Eyes(s, "studio");
            if (threadId.Length > 0) cap["threadId"] = threadId;
            bridge.Send("eyes://capture", cap);
        }
        catch { }
    }

    public static string? ThreadForSession(string sessionId)
    {
        lock (Gate)
            return Sessions.TryGetValue(sessionId, out var session) ? session.ThreadId : null;
    }

    static readonly HashSet<string> ReadOnlyTools = new(StringComparer.OrdinalIgnoreCase)
    {
        "search_game_tree", "inspect_instance", "script_read", "script_search", "script_grep",
        "get_console_output", "get_studio_state", "screen_capture", "list_roblox_studios",
        "list_skills", "nk_read_file", "nk_list_dir", "fetch", "read", "web_fetch",
    };

    static string? DecidePermission(AppState s, string sessionId, JsonObject toolCall, TauriBridge? bridge)
    {
        var mode = Json.Str(s.Settings, "permissionMode", "auto_read");
        if (mode != "auto_all" && mode != "auto_read") return null;
        var title = Json.Str(toolCall, "title");
        var shortName = title;
        var marker = title.LastIndexOf("__", StringComparison.Ordinal);
        if (title.StartsWith("mcp__", StringComparison.Ordinal) && marker > 4) shortName = title[(marker + 2)..];
        else if (title.StartsWith("mcp__", StringComparison.Ordinal)) shortName = title[5..];
        if (mode == "auto_read" && !ReadOnlyTools.Contains(shortName)) return null;
        if (bridge != null)
        {
            bridge.Send("agent://permission-auto", new JsonObject
            {
                ["sessionId"] = sessionId,
                ["toolCall"] = toolCall.DeepClone(),
            });
        }
        return "allow_once";
    }

    static JsonArray McpServersFor(AppState s)
    {
        var arr = new JsonArray();
        var studio = Json.Str(s.Settings, "studioMcpPath");
        if (studio.Length > 0 && File.Exists(studio))
        {
            arr.Add(new JsonObject
            {
                ["name"] = "Roblox_Studio",
                ["command"] = "cmd.exe",
                ["args"] = new JsonArray("/c", studio),
                ["env"] = new JsonArray(),
            });
        }
        if (Json.Arr(s.Settings, "mcpServers") is JsonArray custom)
        {
            foreach (var node in custom)
            {
                if (node is not JsonObject o) continue;
                if (!Json.Bool(o, "enabled", true)) continue;
                var args = Json.Str(o, "args").Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var argsArr = new JsonArray();
                foreach (var a in args) argsArr.Add(a);
                arr.Add(new JsonObject
                {
                    ["name"] = Json.Str(o, "name"),
                    ["command"] = Json.Str(o, "command"),
                    ["args"] = argsArr,
                    ["env"] = new JsonArray(),
                });
            }
        }
        return arr;
    }
}
