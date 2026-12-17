using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NkHost;

/// <summary>
/// Thread store: %APPDATA%\dev.nuansakits.ade\threads\&lt;uuid&gt;.json
/// (verified on disk: one file per thread, flat JSON object).
/// </summary>
public static class Threads
{
    static string Dir(AppState s) => Path.Combine(s.SettingsDir, "threads");

    public static JsonArray List(AppState s)
    {
        var arr = new JsonArray();
        var dir = Dir(s);
        if (!Directory.Exists(dir)) return arr;
        var rows = new List<(long updated, JsonObject obj)>();
        foreach (var file in Directory.EnumerateFiles(dir, "*.json"))
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(file)) is not JsonObject t) continue;
                rows.Add((Json.Long(t, "updatedAt"), t));
            }
            catch { }
        }
        foreach (var (_, t) in rows.OrderByDescending(r => r.updated))
        {
            arr.Add(new JsonObject
            {
                ["id"] = t["id"]?.DeepClone(),
                ["title"] = t["title"]?.DeepClone() ?? "New thread",
                ["createdAt"] = t["createdAt"]?.DeepClone(),
                ["updatedAt"] = t["updatedAt"]?.DeepClone(),
                ["sessionId"] = t["sessionId"]?.DeepClone(),
                ["studio"] = t["studio"]?.DeepClone(),
            });
        }
        return arr;
    }

    static void ValidateId(string id)
    {
        if (id.Length == 0) throw BridgeError.Err("Thread has no id");
        if (id.Any(c => !(char.IsLetterOrDigit(c) || c == '-' || c == '_'))) throw BridgeError.Err("Invalid thread id");
    }

    public static JsonObject Get(AppState s, string id)
    {
        ValidateId(id);
        var path = Path.Combine(Dir(s), id + ".json");
        if (!File.Exists(path)) throw BridgeError.Err("not found");
        if (JsonNode.Parse(File.ReadAllText(path)) is JsonObject t) return t;
        throw BridgeError.Err("not found");
    }

    public static object? Save(AppState s, JsonObject? thread)
    {
        if (thread == null) throw BridgeError.Err("thread is required");
        var id = Json.Str(thread, "id");
        if (id.Length == 0)
        {
            id = Guid.NewGuid().ToString();
            thread["id"] = id;
        }
        ValidateId(id);
        thread["updatedAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (!thread.ContainsKey("createdAt")) thread["createdAt"] = thread["updatedAt"]!.DeepClone();
        if (!thread.ContainsKey("items")) thread["items"] = new JsonArray();
        Directory.CreateDirectory(Dir(s));
        var path = Path.Combine(Dir(s), id + ".json");
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, thread.ToJsonString());
        File.Move(tmp, path, true);
        return null;
    }

    public static object? Delete(AppState s, string id)
    {
        ValidateId(id);
        var path = Path.Combine(Dir(s), id + ".json");
        if (File.Exists(path)) File.Delete(path);
        return null;
    }
}
