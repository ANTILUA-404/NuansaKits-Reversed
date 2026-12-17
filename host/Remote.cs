using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace NkHost;

/// <summary>
/// Remote access (`src\remote.rs`). Server-Sent Events from
/// `https://www.nuansakits.dev/api/remote/pc/stream?id=&amp;name=` carrying phone frames;
/// commands go back through `/api/remote/pc/send?id=`. Protocol strings recovered:
/// "relay answered", "relay closed the stream", "relay went quiet",
/// "Sign in to NuansaKits first", "Remote access is off", "delivered",
/// "connecting"/"offline", events `remote://frame`, `remote://phones`, `remote://status`.
/// </summary>
public static class Remote
{
    const string Server = "https://www.nuansakits.dev";
    const int IdleTimeoutMs = 600000; // HE = 6e5 in the bundle
    static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
    static CancellationTokenSource? cts;
    static string PcId = "";

    public static JsonObject Info(AppState s)
    {
        var custom = Json.Str(s.Settings, "remotePcId");
        return new JsonObject
        {
            ["name"] = custom.Length > 0 ? custom : Environment.MachineName,
            ["pcId"] = custom,
        };
    }

    public static object Start(AppState s, string pcId, string name, BridgeCtx ctx, TauriBridge bridge)
    {
        var token = Account.Token(s) ?? throw BridgeError.Err("Sign in to NuansaKits to use remote access.");
        Stop(s);
        PcId = pcId.Length > 0 ? pcId : Environment.MachineName;
        s.Settings["remotePcId"] = PcId;
        s.Settings["remoteEnabled"] = true;
        SettingsStore.Save(s, s.Settings);

        cts = new CancellationTokenSource();
        var ct = cts.Token;
        var label = name.Length > 0 ? name : Environment.MachineName;
        bridge.Send("remote://status", new JsonObject { ["state"] = "connecting", ["detail"] = "" });

        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get,
                        $"{Server}/api/remote/pc/stream?id={Uri.EscapeDataString(PcId)}&name={Uri.EscapeDataString(label)}");
                    req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                    req.Headers.Accept.ParseAdd("text/event-stream");
                    req.Headers.UserAgent.ParseAdd("NuansaKits/0.2.36");
                    using var res = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                    if (!res.IsSuccessStatusCode)
                    {
                        bridge.Send("remote://status", new JsonObject
                        {
                            ["state"] = "offline",
                            ["detail"] = $"relay answered {(int)res.StatusCode}",
                        });
                        await Task.Delay(5000, ct);
                        continue;
                    }
                    bridge.Send("remote://status", new JsonObject { ["state"] = "online", ["detail"] = "" });
                    using var stream = await res.Content.ReadAsStreamAsync(ct);
                    using var reader = new StreamReader(stream, Encoding.UTF8);
                    string? line;
                    var lastEvent = "message";
                    var dataBuf = new StringBuilder();
                    async Task FlushEvent()
                    {
                        if (dataBuf.Length == 0) return;
                        var data = dataBuf.ToString().Trim();
                        dataBuf.Clear();
                        if (data.Length == 0) return;
                        JsonNode? parsed;
                        try { parsed = JsonNode.Parse(data); }
                        catch { return; }
                        if (lastEvent == "phones")
                        {
                            bridge.Send("remote://phones", (parsed is JsonArray arr ? arr : parsed?["phones"] ?? parsed)?.DeepClone());
                        }
                        else if (lastEvent == "frame")
                        {
                            var f = parsed as JsonObject;
                            bridge.Send("remote://frame", new JsonObject
                            {
                                ["from"] = Json.Str(f ?? new JsonObject(), "from", Json.Str(f ?? new JsonObject(), "phone")),
                                ["frame"] = f?.ContainsKey("frame") == true ? f["frame"]?.DeepClone() : parsed?.DeepClone(),
                            });
                        }
                        else if (parsed is JsonObject payload)
                        {
                            var kind = Json.Str(payload, "type");
                            if (kind == "phones") bridge.Send("remote://phones", payload["phones"]?.DeepClone() ?? payload.DeepClone());
                            else if (kind == "frame") bridge.Send("remote://frame", payload.DeepClone());
                            else if (kind == "ping" || kind == "pong") { }
                            else if (kind == "status" || kind == "error") bridge.Send("remote://status", payload.DeepClone());
                        }
                    }
                    while (!ct.IsCancellationRequested && (line = await reader.ReadLineAsync(ct)) != null)
                    {
                        if (line.Length == 0) { await FlushEvent(); lastEvent = "message"; continue; }
                        if (line.StartsWith(":", StringComparison.Ordinal)) continue;
                        if (line.StartsWith("event:", StringComparison.Ordinal)) { lastEvent = line[6..].Trim(); continue; }
                        if (line.StartsWith("data:", StringComparison.Ordinal))
                        {
                            if (dataBuf.Length > 0) dataBuf.Append('\n');
                            dataBuf.Append(line[5..].TrimStart());
                        }
                    }
                    await FlushEvent();
                    bridge.Send("remote://status", new JsonObject { ["state"] = "offline", ["detail"] = "relay closed the stream" });
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    bridge.Send("remote://status", new JsonObject { ["state"] = "offline", ["detail"] = "relay went quiet: " + ex.Message });
                    try { await Task.Delay(5000, ct); } catch { break; }
                }
            }
        }, ct);
        return null;
    }

    public static object? Stop(AppState s)
    {
        cts?.Cancel();
        cts = null;
        PcId = "";
        s.Settings["remoteEnabled"] = false;
        SettingsStore.Save(s, s.Settings);
        return null;
    }

    public static object? Send(AppState s, JsonObject args)
    {
        var token = Account.Token(s) ?? throw BridgeError.Err("Sign in to NuansaKits first");
        if (PcId.Length == 0) throw BridgeError.Err("Remote access is off");
        var body = args.ToJsonString();
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{Server}/api/remote/pc/send?id={Uri.EscapeDataString(PcId)}")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        req.Headers.UserAgent.ParseAdd("NuansaKits/0.2.36");
        using var res = Http.Send(req);
        if (!res.IsSuccessStatusCode) throw BridgeError.Err($"relay answered {(int)res.StatusCode}");
        return "delivered";
    }
}

/// <summary>
/// Discord rich presence (`discord-rich-presence` crate, app id 1571178300922003606).
/// The bundle sends `Agent is building in Roblox Studio` / `Building a Roblox game`
/// with a `with &lt;model&gt;` state.
/// </summary>
public static class Presence
{
    const string AppId = "1571178300922003606";
    static string last = "";

    public static object? Set(AppState s, JsonNode? status)
    {
        var details = "";
        var state = "";
        if (status is JsonObject o)
        {
            details = Json.Str(o, "details");
            state = Json.Str(o, "state");
        }
        var payload = $"{details}|{state}";
        if (payload == last) return null;
        last = payload;

        var dir = Path.Combine(Path.GetTempPath(), "discord-ipc-" + Environment.UserName);
        foreach (var n in Enumerable.Range(0, 10))
        {
            var pipe = $@"\\?\pipe\discord-ipc-{n}";
            try
            {
                using var client = new System.IO.Pipes.NamedPipeClientStream(".", $"discord-ipc-{n}", System.IO.Pipes.PipeDirection.InOut);
                client.Connect(150);
                var handshake = Frame(new JsonObject { ["v"] = 1, ["client_id"] = AppId });
                client.Write(handshake, 0, handshake.Length);
                var activity = Frame(new JsonObject
                {
                    ["cmd"] = "SET_ACTIVITY",
                    ["args"] = new JsonObject
                    {
                        ["pid"] = Environment.ProcessId,
                        ["activity"] = new JsonObject
                        {
                            ["details"] = details,
                            ["state"] = state,
                            ["assets"] = new JsonObject { ["large_image"] = "nuansakits" },
                        },
                    },
                    ["nonce"] = Guid.NewGuid().ToString(),
                });
                client.Write(activity, 0, activity.Length);
                break;
            }
            catch (Exception ex)
            {
                if (n == 9) Log.Write("presence", "[presence] Discord refused the activity: " + ex.Message);
            }
        }
        return null;
    }

    static byte[] Frame(JsonObject payload)
    {
        var json = Encoding.UTF8.GetBytes(payload.ToJsonString());
        var buffer = new byte[8 + json.Length];
        BitConverter.GetBytes(1).CopyTo(buffer, 0);
        BitConverter.GetBytes(json.Length).CopyTo(buffer, 4);
        json.CopyTo(buffer, 8);
        return buffer;
    }
}

/// <summary>
/// Attachments (`src\attach`): `attach_bytes` from the composer, `attach_paths` from
/// drag/drop. Both resolve to `{name, path, bytes, kind}` records the prompt sends.
/// </summary>
public static class Attachments
{
    const long MaxBytes = 50L * 1024 * 1024;

    static string Dir(AppState s) => Path.Combine(Commands.WorkDir(s), ".nuansakits", "attachments");

    public static JsonObject Bytes(AppState s, string name, string base64)
    {
        if (base64.Length == 0) throw BridgeError.Err("Attachments are limited to 50 MB");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(base64); }
        catch (FormatException) { throw BridgeError.Err("Empty attachment."); }
        if (bytes.Length > MaxBytes) throw BridgeError.Err("Attachments are limited to 50 MB");
        var dir = Dir(s);
        Directory.CreateDirectory(dir);
        var safe = Serde.Slug(Path.GetFileNameWithoutExtension(name)) + Path.GetExtension(name);
        if (safe.Length == 0) safe = Guid.NewGuid().ToString("n") + ".bin";
        var path = Path.Combine(dir, safe);
        File.WriteAllBytes(path, bytes);
        return Describe(s, path);
    }

    public static JsonArray Paths(AppState s, JsonArray? paths)
    {
        var arr = new JsonArray();
        if (paths == null) return arr;
        foreach (var node in paths)
        {
            if (node is not JsonValue v || !v.TryGetValue<string>(out var path)) continue;
            if (Directory.Exists(path)) throw BridgeError.Err($"\"{path}\" is a folder; attach files instead");
            if (!File.Exists(path)) continue;
            var info = new FileInfo(path);
            if (info.Length > MaxBytes) throw BridgeError.Err($"{info.Name} is over 50 MB");
            if (info.Length > 20L * 1024 * 1024 && !Assets.Mime(path).StartsWith("image/", StringComparison.OrdinalIgnoreCase) && !path.StartsWith(Commands.WorkDir(s), StringComparison.OrdinalIgnoreCase))
            {
                // Copy large external files into the workspace so the agent can read them.
                Directory.CreateDirectory(Dir(s));
                var dest = Path.Combine(Dir(s), info.Name);
                File.Copy(path, dest, true);
                arr.Add(Describe(s, dest));
                continue;
            }
            arr.Add(Describe(s, path));
        }
        return arr;
    }

    static JsonObject Describe(AppState s, string path)
    {
        var info = new FileInfo(path);
        var mime = Assets.Mime(path);
        var isImage = mime.StartsWith("image/");
        var o = new JsonObject
        {
            ["name"] = info.Name,
            ["path"] = info.FullName,
            ["bytes"] = info.Length,
            ["kind"] = isImage ? "image" : FileKind(path),
            ["rel"] = path.StartsWith(Commands.WorkDir(s), StringComparison.OrdinalIgnoreCase)
                ? Path.GetRelativePath(Commands.WorkDir(s), path).Replace('\\', '/')
                : path,
        };
        if (isImage)
        {
            try
            {
                o["dataUrl"] = $"data:{mime};base64,{Convert.ToBase64String(File.ReadAllBytes(path))}";
            }
            catch { }
        }
        return o;
    }

    static string FileKind(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp" => "image",
            ".mp4" or ".mov" or ".webm" or ".avi" => "video",
            ".mp3" or ".wav" or ".ogg" or ".flac" => "audio",
            _ => "file",
        };
    }
}
