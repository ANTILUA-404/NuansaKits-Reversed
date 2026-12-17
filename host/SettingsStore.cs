using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NkHost;

public sealed class BridgeError : Exception
{
    public string Code { get; }
    public BridgeError(string code, string message) : base(message) { Code = code; }
    public static BridgeError Err(string message) => new("anyhow", message);
}

/// <summary>
/// settings.json at %APPDATA%\dev.nuansakits.ade\settings.json, exactly the 40-key
/// set embedded in the recovered bundle (`ji` defaults in index-By9nNiUQ.js).
/// </summary>
public static class SettingsStore
{
    public static readonly string[] KnownKeys =
    {
        "theme", "accent", "fontSize", "density", "reduceMotion", "agent",
        "customAgentCommand", "customAgentArgs", "workspaceDir", "studioMcpPath",
        "permissionMode", "autoCheckpoint", "verifyByDefault", "injectContext",
        "sendOnEnter", "disabledSkills", "mcpServers", "accounts", "uploadTarget",
        "blenderPath", "discordPresence", "matchUiStyle", "captureAfterTurn",
        "uiStylePins", "providers", "apiModel", "autoCompact", "threadMemory",
        "crossMemory", "crossMemoryScope", "obsidianEnabled", "obsidianVault",
        "obsidianReadOnly", "remoteEnabled", "remotePcId", "remoteDevices",
        "agentPrefs", "voiceEnabled", "voiceLanguage", "voiceDevice",
    };

    static readonly HashSet<string> Known = new(KnownKeys, StringComparer.Ordinal);

    public static string PathFor(AppState st) => Path.Combine(st.SettingsDir, "settings.json");

    public static JsonObject Defaults()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new JsonObject
        {
            ["theme"] = "dark",
            ["accent"] = "iris",
            ["fontSize"] = 13,
            ["density"] = "comfortable",
            ["reduceMotion"] = false,
            ["agent"] = "claude",
            ["customAgentCommand"] = "",
            ["customAgentArgs"] = "",
            ["workspaceDir"] = Path.Combine(home, "Documents", "NuansaKits"),
            ["studioMcpPath"] = Path.Combine(localAppData, "Roblox", "mcp.bat"),
            ["permissionMode"] = "auto_read",
            ["autoCheckpoint"] = true,
            ["verifyByDefault"] = true,
            ["injectContext"] = true,
            ["sendOnEnter"] = true,
            ["disabledSkills"] = new JsonArray(),
            ["mcpServers"] = new JsonArray(),
            ["accounts"] = new JsonArray(),
            ["uploadTarget"] = null,
            ["blenderPath"] = "",
            ["discordPresence"] = true,
            ["matchUiStyle"] = true,
            ["captureAfterTurn"] = true,
            ["uiStylePins"] = new JsonObject(),
            ["providers"] = new JsonArray(),
            ["apiModel"] = "",
            ["autoCompact"] = true,
            ["threadMemory"] = true,
            ["crossMemory"] = false,
            ["crossMemoryScope"] = "place",
            ["obsidianEnabled"] = false,
            ["obsidianVault"] = "",
            ["obsidianReadOnly"] = false,
            ["remoteEnabled"] = false,
            ["remotePcId"] = "",
            ["remoteDevices"] = new JsonArray(),
            ["agentPrefs"] = new JsonObject(),
            ["voiceEnabled"] = true,
            ["voiceLanguage"] = "auto",
            ["voiceDevice"] = "",
        };
    }

    /// <summary>Loads settings.json, filling missing keys from defaults (the Rust
    /// struct uses #[serde(default)] and ignores unknown keys on deserialize).
    /// Writes it back canonicalised to the 40-key schema.</summary>
    public static JsonObject Load(AppState st)
    {
        var merged = Defaults();
        var path = PathFor(st);
        if (File.Exists(path))
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(path)) is JsonObject onDisk)
                {
                    foreach (var kv in onDisk)
                    {
                        if (!Known.Contains(kv.Key)) continue;
                        if (kv.Key == "uploadTarget")
                        {
                            merged[kv.Key] = kv.Value?.DeepClone();
                            continue;
                        }
                        if (kv.Value == null) continue;
                        merged[kv.Key] = kv.Value.DeepClone();
                    }
                }
            }
            catch { }
        }
        Save(st, merged);
        return merged;
    }

    public static void Save(AppState st, JsonObject settings)
    {
        Directory.CreateDirectory(st.SettingsDir);
        var canonical = new JsonObject();
        foreach (var key in KnownKeys)
        {
            if (settings.TryGetPropertyValue(key, out var value))
                canonical[key] = value?.DeepClone();
            else
                canonical[key] = Defaults()[key]?.DeepClone();
        }
        var tmp = PathFor(st) + ".tmp";
        // serde_json pretty output: 2 spaces, UTF-8 without BOM, LF newlines, trailing newline.
        var text = canonical.ToJsonString(new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }).Replace("\r\n", "\n") + "\n";
        File.WriteAllText(tmp, text, new UTF8Encoding(false));
        File.Move(tmp, PathFor(st), true);
        st.Settings = canonical;
    }
}
