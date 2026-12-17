using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace NkHost;

/// <summary>
/// State shared by every Tauri command handler. Mirrors the Rust `AppState`
/// (crate root `nuansakits_lib`) observed in nuansakits.exe 0.2.36.
/// </summary>
public sealed class AppState
{
    public string SettingsDir = DefaultSettingsDir();
    public string AppConfigDir = DefaultConfigDir();
    public string ResourceDir = "";
    public JsonObject Settings = new();
    public string? Token;

    public static string DefaultConfigDir()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return SettingsDirLinuxFallback(appData, "dev.nuansakits.ade");
    }

    public static string DefaultSettingsDir()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return SettingsDirLinuxFallback(appData, "dev.nuansakits.ade");
    }

    static string SettingsDirLinuxFallback(string appData, string id)
    {
        var dir = Path.Combine(appData, id);
        Directory.CreateDirectory(dir);
        return dir;
    }
}

/// <summary>
/// Tauri v2 IPC surface. Every request the recovered bundle sends through
/// `window.__TAURI_INTERNALS__.invoke` lands here.
/// </summary>
public sealed class TauriBridge
{
    readonly AppState state;
    readonly BridgeCtx ctx;
    public event Action<string, object?>? Emit;

    public TauriBridge(AppState state, BridgeCtx ctx)
    {
        this.state = state;
        this.ctx = ctx;
    }

    public void Send(string eventName, object? payload) => Emit?.Invoke(eventName, payload);

    public object? Invoke(string command, JsonObject? args)
    {
        args ??= new JsonObject();
        return Commands.Run(command, args, state, ctx, this);
    }
}

public sealed class BridgeCtx
{
    public required Action<string> EmitToWeb;
    public required Action<JsonObject> PostJsonToWeb;
    public required Action ResolveIpc;
    public required Func<string, string> AssetProtocol;
}

static class Json
{
    public static readonly JsonSerializerOptions Opts = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never,
    };

    public static JsonNode? ToNode(object? value)
    {
        if (value == null) return null;
        return JsonSerializer.SerializeToNode(value, value.GetType(), Opts);
    }

    /// <summary>Reads a scalar out of a JsonValue, whether it was built by hand
    /// (JsonValue.Create) or parsed from JSON (backed by JsonElement).</summary>
    static bool Scalar(JsonNode? node, out System.Text.Json.JsonElement element)
    {
        element = default;
        if (node is not JsonValue v) return false;
        if (v.TryGetValue<System.Text.Json.JsonElement>(out element)) return true;
        var raw = v.ToJsonString();
        using var doc = System.Text.Json.JsonDocument.Parse(raw);
        element = doc.RootElement.Clone();
        return true;
    }

    public static string Str(JsonObject o, string key, string? fallback = null)
    {
        if (o.TryGetPropertyValue(key, out var n) && Scalar(n, out var e))
        {
            return e.ValueKind switch
            {
                System.Text.Json.JsonValueKind.String => e.GetString() ?? "",
                System.Text.Json.JsonValueKind.Null => fallback ?? "",
                _ => e.GetRawText(),
            };
        }
        return fallback ?? "";
    }

    public static bool Bool(JsonObject o, string key, bool fallback = false)
    {
        if (o.TryGetPropertyValue(key, out var n) && Scalar(n, out var e))
        {
            return e.ValueKind switch
            {
                System.Text.Json.JsonValueKind.True => true,
                System.Text.Json.JsonValueKind.False => false,
                System.Text.Json.JsonValueKind.String => e.GetString() == "true",
                System.Text.Json.JsonValueKind.Number => e.GetDouble() != 0,
                _ => fallback,
            };
        }
        return fallback;
    }

    public static long Long(JsonObject o, string key, long fallback = 0)
    {
        if (o.TryGetPropertyValue(key, out var n) && Scalar(n, out var e))
        {
            return e.ValueKind switch
            {
                System.Text.Json.JsonValueKind.Number => e.TryGetInt64(out var l) ? l : (long)e.GetDouble(),
                System.Text.Json.JsonValueKind.String => long.TryParse(e.GetString(), out var p) ? p : fallback,
                _ => fallback,
            };
        }
        return fallback;
    }

    public static JsonObject? Obj(JsonObject o, string key) =>
        o.TryGetPropertyValue(key, out var n) ? n as JsonObject : null;

    public static JsonArray? Arr(JsonObject o, string key) =>
        o.TryGetPropertyValue(key, out var n) ? n as JsonArray : null;
}
