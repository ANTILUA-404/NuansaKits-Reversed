using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
namespace NkHost;
/// <summary>
/// Screen capture (`src\capture.rs`, `src\eyes.rs`, `src\shots.rs`). `eyes_capture`
/// grabs a frame from Studio (viewport) or the desktop, stores it under
/// &lt;workspace&gt;/captures/&lt;thread&gt;/&lt;stamp&gt;.png and returns the payload the chat
/// renders: { threadId, source, path, caption }.
/// </summary>
public static class Capture
{
    static string CapturesDir(AppState s) => Path.Combine(Commands.WorkDir(s), "captures");

    public static JsonObject Eyes(AppState s, string source, string threadId = "")
    {
        var dir = CapturesDir(s);
        Directory.CreateDirectory(dir);
        var stamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var rel = $"captures/{stamp}.jpg";
        var full = Path.Combine(Commands.WorkDir(s), rel);
        var kind = source == "studio" ? "studio" : "screen";
        var hasImage = false;
        if (kind == "studio")
        {
            var studio = Studio.Active;
            if (studio == null) throw BridgeError.Err("No Studio place is open.");
            // First ask Studio MCP for a framed viewport capture; fall back to the plain
            // screen_capture tool on older Studio builds.
            JsonNode? shot = null;
            try { shot = studio.Call("screen_capture", new JsonObject { ["camera_position"] = null, ["look_at_position"] = null }); }
            catch { }
            if (shot == null)
            {
                try { shot = studio.Call("screen_capture", new JsonObject { }); }
                catch { }
            }
            if (shot == null) throw BridgeError.Err("Studio returned no image (screen capture works in Edit mode)");
            hasImage = TryExtractImage(shot, full);
            if (!hasImage) throw BridgeError.Err("Studio returned no image (screen capture works in Edit mode)");
        }
        else
        {
            // Desktop capture; the exact desktop-bitmap path is equivalent to a screen grab.
            GrabDesktop(full);
            hasImage = File.Exists(full);
        }
        return new JsonObject
        {
            ["threadId"] = threadId,
            ["source"] = source,
            ["path"] = rel,
            ["caption"] = source == "studio" ? "Studio after this turn" : "Screen",
        };
    }

    static bool TryExtractImage(JsonNode? result, string destination)
    {
        if (result?["content"] is not JsonArray content) return false;
        foreach (var node in content)
        {
            if (node is not JsonObject o) continue;
            if (Json.Str(o, "type") != "image") continue;
            var data = Json.Str(o, "data");
            if (data.Length == 0) continue;
            try
            {
                File.WriteAllBytes(destination, Convert.FromBase64String(data));
                return true;
            }
            catch { }
        }
        return false;
    }

    public static void GrabDesktop(string destination)
    {
        var bounds = System.Windows.Forms.Screen.PrimaryScreen!.Bounds;
        using var bmp = new Bitmap(bounds.Width, bounds.Height);
        using (var g = Graphics.FromImage(bmp))
            g.CopyFromScreen(bounds.X, bounds.Y, 0, 0, bounds.Size);
        var codec = ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.MimeType == "image/jpeg");
        if (codec != null && destination.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
        {
            var ep = new EncoderParameters(1);
            ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 85L);
            bmp.Save(destination, codec, ep);
        }
        else bmp.Save(destination, ImageFormat.Png);
    }
}

/// <summary>
/// Animation transfer (`src\animxfer.rs`). The recovered Luau scripts are
/// `app/tools/scan_animations.luau` and `apply_animations.luau`; this class adds the
/// ownership classification, Roblox Open Cloud re-upload and progress events.
/// </summary>
public static class Animation
{
    static string Dir(AppState s) => Path.Combine(Commands.WorkDir(s), "animations");
    static readonly System.Net.Http.HttpClient DetailsHttp = new() { Timeout = TimeSpan.FromSeconds(15) };
    public static JsonObject Scan(AppState s, string studioId)
    {
        var studio = Studio.Active ?? throw BridgeError.Err("No Studio place is open.");
        if (studioId.Length > 0) studio.SetTarget(studioId, studio.PlaceName);
        var script = Luau.ByName("scan_animations");
        var result = studio.Call("execute_luau", new JsonObject { ["code"] = script });
        var raw = Luau.Unwrap(result) ?? throw BridgeError.Err("No animations found in this place");
        var items = new JsonArray();
        var scannedIds = raw["ids"] as JsonArray ?? new JsonArray();
        var accounts = (s.Settings["accounts"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().ToList();
        var cookie = accounts.FirstOrDefault(a => Json.Str(a, "kind") == "cookie");
        var key = accounts.FirstOrDefault(a => Json.Str(a, "kind") == "apikey");
        var ownerAccount = cookie ?? key;
        var target = s.Settings["uploadTarget"] as JsonObject;
        var targetId = target == null ? "" : Json.Str(target, "creatorId");
        var targetType = target == null ? "" : Json.Str(target, "creatorType");
        var ownId = cookie == null ? Json.Str(key ?? new JsonObject(), "creatorId") : Json.Str(cookie, "userId");
        var ownType = key != null && cookie == null ? Json.Str(key, "creatorType", "user") : "user";
        var userGroups = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        if (cookie != null)
        {
            try
            {
                var groups = RobloxAssetApi.For(s).Groups(Json.Str(cookie, "cookie"), "", Json.Str(cookie, "userId"));
                foreach (var g in groups.OfType<JsonObject>())
                {
                    var gid = Json.Str(g["group"] as JsonObject ?? g, "id");
                    if (gid.Length > 0) userGroups.Add(gid);
                }
            }
            catch { }
        }
        foreach (var node in scannedIds)
        {
            if (node is not JsonObject entry) continue;
            var id = Json.Str(entry, "id");
            var refs = Json.Long(entry, "refs");
            var where = entry["where"]?.DeepClone() as JsonArray ?? new JsonArray();
            var status = "unknown";
            var creator = new JsonObject { ["type"] = "user", ["id"] = 0, ["name"] = "unknown" };
            string? error = null;
            var name = "Animation";
            try
            {
                var detail = FetchDetails(id) ?? throw new InvalidOperationException("Roblox didn't say who owns it.");
                var assetType = Json.Str(detail, "assetTypeId");
                if (assetType.Length > 0 && assetType != "24")
                {
                    // AssetTypeId 24 is Animation in Roblox's catalog.
                    error = "Not an animation";
                    status = "unknown";
                }
                name = Json.Str(detail, "name", "Animation");
                if (detail["creator"] is JsonObject c)
                {
                    var ctype = Json.Str(c, "creatorType", "user").ToLowerInvariant();
                    var cid = Json.Str(c, "creatorTargetId", "0");
                    var cname = Json.Str(c, "name", "Roblox");
                    creator = new JsonObject { ["type"] = ctype, ["id"] = long.TryParse(cid, out var cv) ? cv : 0, ["name"] = cname };
                    if (ctype == "user" && cid == "1" && cname.Equals("Roblox", StringComparison.OrdinalIgnoreCase))
                        status = "roblox";
                    else if (target != null && targetId.Length > 0 && targetType.Equals(ctype, StringComparison.OrdinalIgnoreCase) && targetId == cid)
                        status = "already";
                    else if (ownerAccount != null && ownType.Equals(ctype, StringComparison.OrdinalIgnoreCase) && ownId == cid)
                        status = "move";
                    else if (ctype == "group" && userGroups.Contains(cid))
                        status = "move";
                    else
                        status = "foreign";
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                status = "unknown";
            }
            var item = new JsonObject
            {
                ["id"] = id,
                ["name"] = name,
                ["status"] = status,
                ["refs"] = refs,
                ["where"] = where,
                ["creator"] = creator,
            };
            if (error != null) item["error"] = error;
            items.Add(item);
        }
        return new JsonObject
        {
            ["place"] = raw["place"]?.DeepClone() ?? "",
            ["placeId"] = raw["placeId"]?.DeepClone() ?? 0,
            ["creatorType"] = raw["creatorType"]?.DeepClone() ?? "",
            ["creatorId"] = raw["creatorId"]?.DeepClone() ?? 0,
            ["truncated"] = Json.Bool(raw, "truncated"),
            ["skipped"] = 0,
            ["scanned"] = raw["scanned"]?.DeepClone() ?? new JsonObject { ["instances"] = 0, ["scripts"] = 0 },
            ["items"] = items,
            ["target"] = target?.DeepClone(),
        };
    }
    static JsonObject? FetchDetails(string id)
    {
        try
        {
            using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get,
                $"https://economy.roblox.com/v2/assets/{Uri.EscapeDataString(id)}/details");
            req.Headers.UserAgent.ParseAdd("NuansaKits/0.1");
            using var res = DetailsHttp.Send(req);
            if (!res.IsSuccessStatusCode) return null;
            return JsonNode.Parse(res.Content.ReadAsStringAsync().GetAwaiter().GetResult()) as JsonObject;
        }
        catch { return null; }
    }
    public static JsonObject Transfer(AppState s, JsonArray? ids, TauriBridge? bridge = null)
    {
        var list = new List<string>();
        if (ids != null)
            foreach (var n in ids)
            {
                var raw = n is JsonValue v && v.TryGetValue<string>(out var sval) ? sval : n?.ToJsonString()?.Trim('"') ?? "";
                if (raw.Length > 0) list.Add(raw);
            }
        if (list.Count == 0) throw BridgeError.Err("Pick at least one animation");
        if (list.Count > 200) throw BridgeError.Err("Move up to 200 animations at a time");
        var accounts = (s.Settings["accounts"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().ToList();
        var target = s.Settings["uploadTarget"] as JsonObject;
        var accountId = target == null ? "" : Json.Str(target, "accountId");
        var account = accounts.FirstOrDefault(a => Json.Str(a, "id") == accountId)
                      ?? accounts.FirstOrDefault(a => Json.Str(a, "kind") == "cookie")
                      ?? accounts.FirstOrDefault(a => Json.Str(a, "kind") == "apikey");
        if (account == null) throw BridgeError.Err("Downloading needs a cookie account or an API key. Add one in Settings Accounts.");
        if (accounts.All(a => Json.Str(a, "kind") != "cookie") && accounts.All(a => Json.Str(a, "kind") != "apikey"))
            throw BridgeError.Err("Downloading needs a cookie account or an API key. Add one in Settings Accounts.");
        if (accounts.All(a => Json.Str(a, "kind") != "apikey"))
            throw BridgeError.Err("Uploading needs an Open Cloud API key. Add one in Settings Accounts.");
        if (target == null) throw BridgeError.Err("Set an upload target first");
        var api = RobloxAssetApi.For(s);
        var results = new JsonArray();
        var map = new JsonObject();
        var failed = 0;
        var dir = Dir(s);
        Directory.CreateDirectory(dir);
        var done = 0;
        var total = list.Count;
        bridge?.Send("anim://progress", new JsonObject { ["done"] = 0, ["total"] = total });
        foreach (var from in list)
        {
            try
            {
                var bytes = api.Download(from);
                if (!LooksLikeRbxm(bytes))
                    throw new BridgeError("anyhow", "Roblox sent something that isn't an animation file");
                var path = Path.Combine(dir, $"download-{from}.rbxm");
                File.WriteAllBytes(path, bytes);
                var upload = api.Upload(path, "Animation", $"Animation {from}", "Moved with NuansaKits Animation Transfer");
                var operationId = Json.Str(upload, "operationId");
                if (operationId.Length == 0)
                    operationId = Json.Str(upload, "path");
                var assetId = api.WaitOperation(operationId);
                if (assetId.Length == 0) throw BridgeError.Err("Roblox finished without an asset id: " + operationId);
                var newId = assetId.StartsWith("rbxassetid://", StringComparison.Ordinal) ? assetId : "rbxassetid://" + assetId;
                map[from] = newId;
                results.Add(new JsonObject
                {
                    ["id"] = from,
                    ["ok"] = true,
                    ["name"] = $"Animation {from}",
                    ["newId"] = newId,
                });
                try { File.Delete(path); } catch { }
            }
            catch (Exception ex)
            {
                failed++;
                results.Add(new JsonObject { ["id"] = from, ["ok"] = false, ["error"] = ex.Message });
            }
            done++;
            bridge?.Send("anim://progress", new JsonObject { ["done"] = done, ["total"] = total });
        }
        string? mapFile = null;
        if (map.Count > 0)
        {
            var fileName = $"map-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}.json";
            var full = Path.Combine(dir, fileName);
            File.WriteAllText(full, map.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            mapFile = "animations/" + fileName;
        }
        return new JsonObject
        {
            ["results"] = results,
            ["map"] = map,
            ["mapFile"] = mapFile,
            ["failed"] = failed,
        };
    }
    static bool LooksLikeRbxm(byte[] bytes)
    {
        if (bytes.Length == 0) return false;
        var head = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 128)).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (head.StartsWith("<roblox", StringComparison.OrdinalIgnoreCase)) return true;
        // Roblox binary rbxm/rbxmx starts with the signature `<roblox!` as well; some
        // older binary blobs start with RBX0 / a zstd frame after a small header.
        return bytes.Length > 4 && bytes[0] == 0x1B && bytes[1] == 0x4C && bytes[2] == 0x75 && bytes[3] == 0x61;
    }
    public static JsonObject Apply(AppState s, string studioId, JsonObject? map, TauriBridge? bridge = null)
    {
        var studio = Studio.Active ?? throw BridgeError.Err("No Studio place is open.");
        if (studioId.Length > 0) studio.SetTarget(studioId, studio.PlaceName);
        var mapJson = (map ?? new JsonObject()).ToJsonString();
        var script = Luau.ByName("apply_animations", new Dictionary<string, string> { ["__MAP__"] = mapJson });
        var result = studio.Call("execute_luau", new JsonObject { ["code"] = script });
        var json = Luau.Unwrap(result);
        return json ?? new JsonObject
        {
            ["place"] = "",
            ["counts"] = new JsonObject { ["animations"] = 0, ["values"] = 0, ["attributes"] = 0, ["scripts"] = 0, ["replaced"] = 0 },
            ["failed"] = new JsonArray(),
            ["edited"] = new JsonArray(),
        };
    }
}
/// <summary>
/// Luau payloads recovered byte-exact from `.rdata` and kept as clean files in
/// `app/tools/`. Placeholders are filled by the host before sending the script to
/// Studio's `execute_luau`.
/// </summary>
public static class Luau
{
    public static readonly IReadOnlyDictionary<string, string> Files = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["scan_animations"] = "scan_animations.luau",
        ["apply_animations"] = "apply_animations.luau",
        ["checkpoint"] = "checkpoint.luau",
        ["checkpoint_index"] = "checkpoint_index.luau",
        ["checkpoint_fetch"] = "checkpoint_fetch.luau",
        ["checkpoint_lib"] = "checkpoint_lib.luau",
        ["rig_capture"] = "rig_capture.luau",
        ["ui_style"] = "ui_style_scan.luau",
        ["ui_style_scan"] = "ui_style_scan.luau",
        ["avatar_candidates"] = "avatar_candidates.luau",
        ["avatar_export_parts"] = "avatar_export_parts.luau",
        ["avatar_export_mesh"] = "avatar_export_mesh.luau",
    };
    public static string Read(string name)
    {
        if (!Files.TryGetValue(name, out var file)) file = name.EndsWith(".luau", StringComparison.Ordinal) ? name : name + ".luau";
        var root = Commands.Root(ProgramState.Current);
        var path = Path.Combine(root, "tools", file);
        if (!File.Exists(path)) throw BridgeError.Err("Unknown script " + name);
        return File.ReadAllText(path);
    }
    public static string ByName(string name, IReadOnlyDictionary<string, string>? parameters = null)
    {
        var text = Read(name);
        if (parameters != null)
        {
            foreach (var kv in parameters)
                text = text.Replace(kv.Key, kv.Value, StringComparison.Ordinal);
        }
        return text;
    }
    public static string Quoted(string value) => JsonSerializer.Serialize(value);
    public static string? PayloadText(JsonNode? result)
    {
        if (result?["content"] is JsonArray content)
        {
            foreach (var node in content)
            {
                if (node is not JsonObject o) continue;
                if (Json.Str(o, "type") == "text" && o["text"] is JsonValue tv && tv.TryGetValue<string>(out var text))
                    return text;
                var raw = Json.Str(o, "text");
                if (raw.Length > 0) return raw;
            }
        }
        return null;
    }
    public static string? UnwrapRaw(JsonNode? result)
    {
        var text = PayloadText(result);
        if (text == null) return null;
        var start = text.IndexOf("<<NK>>", StringComparison.Ordinal);
        var end = text.IndexOf("<<END>>", start < 0 ? 0 : start, StringComparison.Ordinal);
        if (start < 0 || end < 0 || end <= start) return null;
        return text[(start + 6)..end];
    }
    public static JsonNode? UnwrapAny(JsonNode? result)
    {
        var payload = UnwrapRaw(result);
        if (payload == null) return null;
        try { return JsonNode.Parse(payload); }
        catch { return null; }
    }
    public static JsonObject? Unwrap(JsonNode? result) => UnwrapAny(result) as JsonObject;
    public static JsonArray? UnwrapArray(JsonNode? result) => UnwrapAny(result) as JsonArray;
}
/// <summary>
/// Claude Design bridge (`src\cdbridge.rs`). Projects live at
/// &lt;workspace&gt;/cd/&lt;slug&gt;/project.json with the model + moves; `cd_scripts` returns
/// the two first-party JavaScript files (`nk-convert.js`, `nk-hook.js`) that the
/// Design page loads.
/// </summary>
public static class CdBridge
{
    static string ImportsDir(AppState s) => Path.Combine(Commands.WorkDir(s), "imports");
    const long MaxExportBytes = 200L * 1024 * 1024;
    sealed class Entry
    {
        public string Slug = "";
        public string Dir = "";
        public string Html = "";
        public string Hook = "missing";
        public string Page = "";
        public JsonObject? Stats;
        public JsonObject? Studio;
    }
    static List<Entry> Entries(AppState s)
    {
        var list = new List<Entry>();
        var root = ImportsDir(s);
        if (!Directory.Exists(root)) return list;
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            try
            {
                var slug = Path.GetFileName(dir);
                var htmls = Directory.EnumerateFiles(dir, "*.html")
                    .Where(f => !Path.GetFileName(f).Equals("nk-bridge.html", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(f => new FileInfo(f).Length)
                    .ToList();
                if (htmls.Count == 0) continue;
                var html = htmls[0];
                var e = new Entry
                {
                    Slug = slug,
                    Dir = dir,
                    Html = Path.GetFileName(html),
                    Page = "nk-bridge.html",
                };
                var hookFile = Path.Combine(dir, "nk-hook.js");
                if (File.Exists(hookFile))
                    e.Hook = File.ReadAllText(hookFile).Contains("written automatically") ? "written automatically" : "custom";
                else
                {
                    try
                    {
                        var source = File.ReadAllText(html);
                        if (System.Text.RegularExpressions.Regex.IsMatch(source, @"window\.__nk\s*="))
                            e.Hook = "custom";
                    }
                    catch { }
                }
                var statsPath = Path.Combine(dir, "stats.json");
                if (!File.Exists(statsPath)) statsPath = Path.Combine(dir, "roblox", "stats.json");
                if (File.Exists(statsPath))
                    e.Stats = JsonNode.Parse(File.ReadAllText(statsPath)) as JsonObject;
                var studioPath = Path.Combine(dir, "studio.json");
                if (!File.Exists(studioPath)) studioPath = Path.Combine(dir, "roblox", "studio.json");
                if (File.Exists(studioPath))
                    e.Studio = JsonNode.Parse(File.ReadAllText(studioPath)) as JsonObject;
                list.Add(e);
            }
            catch { }
        }
        return list.OrderByDescending(e => Directory.GetLastWriteTimeUtc(e.Dir)).ToList();
    }
    static JsonObject ToJson(Entry e)
    {
        var o = new JsonObject
        {
            ["slug"] = e.Slug,
            ["name"] = Path.GetFileNameWithoutExtension(e.Html),
            ["dir"] = e.Dir,
            ["html"] = e.Html,
            ["hook"] = e.Hook,
            ["page"] = e.Page,
        };
        if (e.Stats != null) o["stats"] = e.Stats.DeepClone();
        if (e.Studio != null) o["studio"] = e.Studio.DeepClone();
        return o;
    }
    public static JsonArray List(AppState s)
    {
        var arr = new JsonArray();
        foreach (var e in Entries(s)) arr.Add(ToJson(e));
        return arr;
    }
    public static JsonObject Import(AppState s, string path)
    {
        if (!File.Exists(path)) throw BridgeError.Err($"{path} not found");
        var info = new FileInfo(path);
        if (info.Length > MaxExportBytes) throw BridgeError.Err($"The export is too large ({info.Length / (1024 * 1024)} MB is too large)");
        System.IO.Compression.ZipArchive archive;
        try { archive = System.IO.Compression.ZipFile.OpenRead(path); }
        catch (Exception ex) { throw BridgeError.Err("Not a .zip export: " + ex.Message); }
        // Pick the HTML page: the largest .html in the archive that is not a
        // library/readme page; Claude Design exports a single Project HTML.
        var htmlEntries = archive.Entries
            .Where(en => !string.IsNullOrEmpty(en.Name) &&
                         en.Name.EndsWith(".html", StringComparison.OrdinalIgnoreCase) &&
                         !en.FullName.Contains("__MACOSX", StringComparison.Ordinal))
            .OrderByDescending(en => en.Length)
            .ToList();
        if (htmlEntries.Count == 0)
        {
            archive.Dispose();
            throw BridgeError.Err("The export has no .html page");
        }
        var page = htmlEntries[0];
        var slug = Serde.Slug(Path.GetFileNameWithoutExtension(page.Name));
        if (slug.Length == 0) slug = "design";
        var root = ImportsDir(s);
        var dir = Path.Combine(root, slug);
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        var totalExtracted = 0L;
        foreach (var en in archive.Entries)
        {
            if (string.IsNullOrEmpty(en.Name)) continue;
            var rel = en.FullName.Replace('\\', '/').Replace("\r", "");
            if (rel.StartsWith("/") || rel.Contains("..") || rel.Contains(":")) continue;
            if (rel.Contains("__MACOSX")) continue;
            var dest = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!Path.GetFullPath(dest).StartsWith(Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase)) continue;
            totalExtracted += en.Length;
            if (totalExtracted > MaxExportBytes)
            {
                archive.Dispose();
                throw BridgeError.Err($"The export is too large ({totalExtracted / (1024 * 1024)} MB is too large)");
            }
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            en.ExtractToFile(dest, true);
        }
        archive.Dispose();
        var htmlPath = Path.Combine(dir, page.Name);
        var entry = new Entry
        {
            Slug = slug,
            Dir = dir,
            Html = page.Name,
            Page = "nk-bridge.html",
        };
        var recompute = Entries(s).FirstOrDefault(e => string.Equals(e.Dir, dir, StringComparison.OrdinalIgnoreCase));
        if (recompute != null) entry.Hook = recompute.Hook;
        // Try the automatic hook first; the page must expose a module script and
        // THREE/rig/ANIMS/applyPose variables for it to bind.
        var source = File.ReadAllText(htmlPath);
        var autoApplied = entry.Hook != "missing" && TryBuildBridge(s, entry, out _);
        if (!autoApplied && entry.Hook != "missing")
        {
            // Page did not expose what the automatic hook expects; the agent must
            // connect it by writing nk-hook.js.
            entry.Hook = "missing";
        }
        TryBuildBridge(s, entry, out _);
        var output = ToJson(entry);
        output["hook"] = entry.Hook;
        return output;
    }
    public static JsonObject Save(AppState s, string slug, string name, string data, bool base64)
    {
        if (slug.Length == 0) throw BridgeError.Err("Missing design slug");
        if (name.Length == 0 || name.Contains("..") || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw BridgeError.Err("Bad file name: " + name);
        var dir = Path.Combine(ImportsDir(s), slug);
        if (!Directory.Exists(dir)) throw BridgeError.Err("No imported avatar called \"" + slug + "\"");
        var robloxDir = Path.Combine(dir, "roblox");
        Directory.CreateDirectory(robloxDir);
        var full = (name.Equals("studio.json", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("stats.json", StringComparison.OrdinalIgnoreCase))
            ? Path.Combine(dir, name)
            : Path.Combine(robloxDir, name);
        var bytes = base64 ? SafeBase64(data) : Encoding.UTF8.GetBytes(data);
        File.WriteAllBytes(full, bytes);
        return new JsonObject
        {
            ["slug"] = slug,
            ["name"] = name,
            ["path"] = Path.GetRelativePath(Commands.WorkDir(s), full).Replace('\\', '/'),
            ["bytes"] = bytes.Length,
        };
    }
    static byte[] SafeBase64(string data)
    {
        try { return Convert.FromBase64String(data); }
        catch (FormatException) { throw BridgeError.Err("Invalid base64 data"); }
    }
    /// <summary>Builds `nk-bridge.html` for a design folder. Returns false when the
    /// page has no module script or cannot be hooked automatically.</summary>
    static bool TryBuildBridge(AppState s, Entry entry, out string? error)
    {
        error = null;
        try
        {
            var htmlPath = Path.Combine(entry.Dir, entry.Html);
            if (!File.Exists(htmlPath)) { error = "The export has no .html page"; return false; }
            var html = File.ReadAllText(htmlPath);
            var hookPath = Path.Combine(entry.Dir, "nk-hook.js");
            string hookSource;
            string hookKind;
            if (File.Exists(hookPath))
            {
                hookSource = File.ReadAllText(hookPath);
                hookKind = hookSource.Contains("written automatically") ? "written automatically" : "custom";
            }
            else
            {
                var autoPath = Path.Combine(Commands.Root(ProgramState.Current), "bridge", "nk-auto-hook.js");
                hookSource = File.Exists(autoPath) ? File.ReadAllText(autoPath) : "";
                hookKind = "written automatically";
                if (hookSource.Length == 0) { error = "Could not find this page's rig and moves by itself."; return false; }
            }
            var hasModule = System.Text.RegularExpressions.Regex.IsMatch(html, "<script[^>]*type\\s*=\\s*[\"']module[\"'][^>]*>", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!hasModule)
            {
                error = "The page has no module script";
                entry.Hook = "missing";
                return false;
            }
            if (hookKind == "written automatically" && !File.Exists(hookPath))
            {
                // The auto-hook only binds to the rig/pose identifiers the standard
                // Claude Design template exposes; otherwise the agent must connect it.
                var needs = new[] { "rig", "ANIMS", "applyPose", "ZERO" };
                if (!needs.All(n => System.Text.RegularExpressions.Regex.IsMatch(html, @"\b" + n + @"\b")))
                {
                    error = "Could not find this page's rig and moves by itself.";
                    entry.Hook = "missing";
                    return false;
                }
            }
            var inject = "\n;try {\n" + hookSource + "\n} catch (e) { window.__nkHookError = String(e); }\n";
            // Append the hook to the end of the page's own module script (the last
            // inline module script block); fall back to before </body>.
            var scriptMatches = System.Text.RegularExpressions.Regex.Matches(html, "<script[^>]*type\\s*=\\s*[\"']module[\"'][^>]*>([\\s\\S]*?)</script>", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            string output;
            if (scriptMatches.Count > 0)
            {
                var m = scriptMatches[scriptMatches.Count - 1];
                var insertAt = m.Index + m.Length - "</script>".Length;
                output = html[..insertAt] + inject + html[insertAt..];
            }
            else
            {
                var idx = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
                var wrapped = "<script type=\"module\">" + inject + "</script>\n";
                output = idx >= 0 ? html[..idx] + wrapped + html[idx..] : html + wrapped;
            }
            var bodyEnd = output.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            var convertTag = "<script type=\"module\" src=\"nk-convert.js\"></script>\n";
            output = bodyEnd >= 0 ? output[..bodyEnd] + convertTag + output[bodyEnd..] : output + convertTag;
            File.WriteAllText(Path.Combine(entry.Dir, "nk-convert.js"), File.ReadAllText(Path.Combine(Commands.Root(ProgramState.Current), "bridge", "nk-convert.js")), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(entry.Dir, "nk-bridge.html"), output, new UTF8Encoding(false));
            entry.Hook = hookKind;
            entry.Page = "nk-bridge.html";
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
    public static JsonObject BuildPage(AppState s, string slug)
    {
        var dir = Path.Combine(ImportsDir(s), slug);
        if (!Directory.Exists(dir)) throw BridgeError.Err("No imported design called \"" + slug + "\"");
        var list = Entries(s);
        var entry = list.FirstOrDefault(e => string.Equals(e.Dir, dir, StringComparison.OrdinalIgnoreCase));
        if (entry == null) throw BridgeError.Err("The export has no .html page");
        if (entry.Hook == "missing" && File.Exists(Path.Combine(dir, "nk-hook.js"))) entry.Hook = "custom";
        if (!TryBuildBridge(s, entry, out var error))
            throw BridgeError.Err(error ?? "Could not build the bridge page");
        return new JsonObject
        {
            ["slug"] = slug,
            ["path"] = Path.Combine(dir, "nk-bridge.html"),
            ["html"] = entry.Html,
            ["hook"] = entry.Hook,
        };
    }
    public static JsonObject Scripts(AppState s)
    {
        var root = Commands.Root(ProgramState.Current);
        string Read(string name)
        {
            var p = Path.Combine(root, "bridge", name);
            return File.Exists(p) ? File.ReadAllText(p) : "";
        }
        return new JsonObject
        {
            ["assemble"] = Read("rig.luau"),
            ["vfx"] = Read("nkvfx.luau"),
        };
    }
}
/// <summary>
/// Script checkpoints (`src\checkpoint.rs`). Before/after every turn the Studio side
/// snapshots Lua source containers with the recovered `checkpoint_lib`,
/// `checkpoint_index` and `checkpoint_fetch` scripts; the desktop app stores
/// `&lt;workspace&gt;/.nuansakits/checkpoints/&lt;thread&gt;/&lt;id&gt;.json` with diff hunks, and
/// `checkpoint_revert` replays an op list through the recovered `checkpoint.luau`.
/// </summary>
public static class Checkpoints
{
    sealed class FileDiff
    {
        public string Key = "";
        public JsonArray Path = new();
        public string Status = "modified"; // added | modified | deleted
        public string Before = "";
        public string After = "";
        public bool Reverted;
        public int Additions;
        public int Deletions;
        public JsonArray Hunks = new();
    }
    static string ThreadDir(AppState s, string threadId) =>
        Path.Combine(Commands.WorkDir(s), ".nuansakits", "checkpoints", threadId.Length > 0 ? threadId : "default");
    public static JsonArray List(AppState s, string threadId)
    {
        var arr = new List<(long created, JsonObject o)>();
        var dir = ThreadDir(s, threadId);
        if (!Directory.Exists(dir)) return new JsonArray();
        foreach (var file in Directory.EnumerateFiles(dir, "*.json"))
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(file)) is not JsonObject o) continue;
                var stem = Path.GetFileNameWithoutExtension(file);
                if (!o.ContainsKey("id"))
                    o["id"] = int.TryParse(stem, out var n) ? JsonValue.Create(n) : JsonValue.Create(stem);
                if (!o.ContainsKey("threadId")) o["threadId"] = threadId;
                arr.Add((Json.Long(o, "createdAt"), o));
            }
            catch { }
        }
        var outArr = new JsonArray();
        foreach (var (_, o) in arr.OrderBy(x => int.TryParse(Json.Str(x.o, "id"), out var n) ? n : 0))
        {
            // UI expects `files` to be the count; persisted docs keep the stored file list separately.
            var copy = (JsonObject)o.DeepClone();
            if (copy["files"] is JsonArray filesArr)
            {
                copy["fileCount"] = filesArr.Count;
                copy.Remove("files");
            }
            outArr.Add(copy);
        }
        return outArr;
    }

    public static JsonObject Diff(AppState s, string id)
    {
        var doc = FindCheckpoint(s, id);
        var files = new JsonArray();
        if (doc["files"] is JsonArray saved)
        {
            foreach (var n in saved)
            {
                if (n is not JsonObject o) continue;
                var copy = (JsonObject)o.DeepClone();
                if (!copy.ContainsKey("hunks") && copy["before"] is JsonValue bv && copy["after"] is JsonValue av)
                {
                    var pathArr = copy["path"] as JsonArray ?? new JsonArray();
                    var pathText = string.Join(".", pathArr.Select(x => x?.GetValue<string>() ?? ""));
                    var diff = MakeFileDiff(copy["key"]?.GetValue<string>() ?? pathText, pathArr,
                        bv.GetValue<string>(), av.GetValue<string>());
                    copy["hunks"] = diff.Hunks.DeepClone();
                    copy["additions"] = diff.Additions;
                    copy["deletions"] = diff.Deletions;
                }
                if (!copy.ContainsKey("key")) copy["key"] = string.Join("\u0000", (copy["path"] as JsonArray ?? new JsonArray()).Select(x => x?.GetValue<string>() ?? ""));
                files.Add(copy);
            }
        }
        var result = (JsonObject)doc.DeepClone();
        result["files"] = files;
        return result;
    }
    public static object? Revert(AppState s, string id, string? key)
    {
        var doc = FindCheckpoint(s, id);
        if (doc["files"] is not JsonArray files || files.Count == 0)
            throw BridgeError.Err("Nothing left to revert");
        var ops = new JsonArray();
        var revertedKeys = new List<string>();
        var count = 0;
        foreach (var n in files)
        {
            if (n is not JsonObject f) continue;
            var fkey = Json.Str(f, "key");
            if (fkey.Length == 0)
                fkey = string.Join("\u0000", (f["path"] as JsonArray ?? new JsonArray()).Select(x => x?.GetValue<string>() ?? ""));
            if (!string.IsNullOrEmpty(key) && fkey != key) continue;
            if (Json.Bool(f, "reverted")) continue;
            var parts = (f["path"] as JsonArray ?? new JsonArray()).Select(x => x?.GetValue<string>() ?? "").Where(x => x.Length > 0).ToList();
            if (parts.Count == 0) continue;
            var status = Json.Str(f, "status", "modified");
            var pathArr = new JsonArray();
            foreach (var p in parts) pathArr.Add(p);
            if (status == "added")
            {
                ops.Add(new JsonObject { ["path"] = pathArr, ["action"] = "destroy" });
            }
            else if (status == "deleted")
            {
                ops.Add(new JsonObject
                {
                    ["path"] = pathArr,
                    ["action"] = "create",
                    ["class"] = Json.Str(f, "class", "Script"),
                    ["source"] = Json.Str(f, "before"),
                });
            }
            else
            {
                ops.Add(new JsonObject { ["path"] = pathArr, ["action"] = "set", ["source"] = Json.Str(f, "before") });
            }
            revertedKeys.Add(fkey);
            count++;
        }
        if (ops.Count == 0) throw BridgeError.Err("Nothing left to revert");
        var studio = Studio.Active ?? throw BridgeError.Err("No Studio place is open.");
        var script = Luau.ByName("checkpoint", new Dictionary<string, string> { ["__PAYLOAD__"] = ops.ToJsonString() });
        var result = studio.Call("execute_luau", new JsonObject { ["code"] = script });
        // The script itself returns a plain JSON object rather than the <<NK>> envelope
        // only when run directly; our recovered copy returns the envelope.
        var parsed = Luau.Unwrap(result) ?? (result as JsonObject);
        var done = parsed == null ? count : (int)Json.Long(parsed, "done", count);
        var missed = parsed?["missed"] as JsonArray ?? new JsonArray();
        foreach (var n in files)
        {
            if (n is not JsonObject f) continue;
            var fkey = Json.Str(f, "key");
            if (fkey.Length == 0)
                fkey = string.Join("\u0000", (f["path"] as JsonArray ?? new JsonArray()).Select(x => x?.GetValue<string>() ?? ""));
            if (revertedKeys.Contains(fkey)) f["reverted"] = true;
        }
        var anyLeft = files.OfType<JsonObject>().Any(f => !Json.Bool(f, "reverted"));
        doc["reverted"] = !anyLeft;
        SaveCheckpoint(s, doc);
        return new JsonObject { ["done"] = done, ["missed"] = missed.DeepClone() };
    }
    static JsonObject FindCheckpoint(AppState s, string id)
    {
        if (id.Length == 0) throw BridgeError.Err("Nothing left to revert");
        var fileId = id.TrimStart('#');
        var root = Path.Combine(Commands.WorkDir(s), ".nuansakits", "checkpoints");
        if (!Directory.Exists(root)) throw BridgeError.Err("Nothing left to revert");
        var direct = Directory.EnumerateFiles(root, fileId + ".json", SearchOption.AllDirectories).FirstOrDefault();
        if (direct != null)
        {
            var json = JsonNode.Parse(File.ReadAllText(direct)) as JsonObject;
            if (json != null)
            {
                if (!json.ContainsKey("id")) json["id"] = fileId;
                return json;
            }
        }
        foreach (var file in Directory.EnumerateFiles(root, "*.json", SearchOption.AllDirectories))
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(file)) is JsonObject json &&
                    Json.Str(json, "id") == fileId) return json;
            }
            catch { }
        }
        throw BridgeError.Err("Nothing left to revert");
    }
    static void SaveCheckpoint(AppState s, JsonObject doc)
    {
        var threadId = Json.Str(doc, "threadId", "default");
        var id = Json.Str(doc, "id", "1");
        var dir = ThreadDir(s, threadId);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, id + ".json"),
            doc.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
    }
    // ---- snapshot / diff engine ---------------------------------------------
    static Dictionary<string, string> Snapshot(AppState s, StudioClient studio)
    {
        var lib = Luau.Read("checkpoint_lib");
        const int pageSize = 500;
        var indexScript = lib + "\n" + Luau.ByName("checkpoint_index",
            new Dictionary<string, string> { ["__FROM__"] = "1", ["__COUNT__"] = pageSize.ToString(CultureInfo.InvariantCulture) });
        var pageResult = studio.Call("execute_luau", new JsonObject { ["code"] = indexScript });
        var page = Luau.Unwrap(pageResult) ?? throw BridgeError.Err("Snapshot parse failed: empty index");
        var total = (int)Json.Long(page, "total");
        var items = (page["items"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().ToList();
        for (var from = 1 + pageSize; from <= total; from += pageSize)
        {
            var script = lib + "\n" + Luau.ByName("checkpoint_index",
                new Dictionary<string, string> { ["__FROM__"] = from.ToString(CultureInfo.InvariantCulture), ["__COUNT__"] = pageSize.ToString(CultureInfo.InvariantCulture) });
            var more = Luau.Unwrap(studio.Call("execute_luau", new JsonObject { ["code"] = script }));
            if (more?["items"] is JsonArray arr) items.AddRange(arr.OfType<JsonObject>());
        }
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        const int chunk = 120_000;
        var ordinal = 1;
        foreach (var item in items)
        {
            var pathArr = item["path"] as JsonArray ?? new JsonArray();
            var path = string.Join(".", pathArr.Select(x => x?.GetValue<string>() ?? ""));
            var len = (int)Json.Long(item, "len");
            if (len == 0) { result[path] = ""; ordinal++; continue; }
            var sb = new StringBuilder();
            var start = 1;
            while (start <= len)
            {
                var end = Math.Min(len, start + chunk - 1);
                var reqs = new JsonArray { new JsonArray { ordinal, start, end } };
                var fetchScript = lib + "\n" + Luau.ByName("checkpoint_fetch", new Dictionary<string, string> { ["__REQ__"] = reqs.ToJsonString() });
                var fres = studio.Call("execute_luau", new JsonObject { ["code"] = fetchScript });
                var pieces = Luau.UnwrapArray(fres);
                if (pieces == null || pieces.Count != 1)
                    throw BridgeError.Err("Script fetch returned the wrong number of pieces");
                var piece = pieces[0]?.GetValue<string>() ?? "";
                if (piece.Length == 0) break;
                sb.Append(piece);
                if (end >= len) break;
                // The Luau side extends the end to the next UTF-8 boundary, so ask
                // for the following byte range; any byte already returned is skipped
                // by the next script's `while cont(a) do a += 1 end` guard.
                start = end + 1;
            }
            result[path] = sb.ToString();
            ordinal++;
        }
        return result;
    }
    public static void BeforeTurn(AppState s, string threadId, string label, TauriBridge bridge)
    {
        if (!Json.Bool(s.Settings, "autoCheckpoint", true)) return;
        var studio = Studio.Active;
        if (studio == null)
        {
            bridge.Send("checkpoint://status", new JsonObject
            {
                ["threadId"] = threadId,
                ["status"] = "skipped",
                ["message"] = "No Studio place was connected, so this turn wasn't snapshotted.",
            });
            return;
        }
        try
        {
            bridge.Send("checkpoint://status", new JsonObject
            {
                ["threadId"] = threadId,
                ["status"] = "working",
                ["message"] = "NuansaKits: before agent turn",
            });
            var snap = Snapshot(s, studio);
            var dir = Path.Combine(Commands.WorkDir(s), ".nuansakits", "checkpoints");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"_before-{threadId}.json");
            var obj = new JsonObject
            {
                ["threadId"] = threadId,
                ["label"] = label,
                ["createdAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                ["scripts"] = JsonSerializer.SerializeToNode(snap),
            };
            File.WriteAllText(file, obj.ToJsonString(), new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            bridge.Send("checkpoint://status", new JsonObject
            {
                ["threadId"] = threadId,
                ["status"] = "error",
                ["message"] = "Snapshot failed: " + ex.Message,
            });
        }
    }
    public static void AfterTurn(AppState s, string threadId, TauriBridge bridge)
    {
        if (!Json.Bool(s.Settings, "autoCheckpoint", true)) return;
        var studio = Studio.Active;
        if (studio == null) return;
        var beforeFile = Path.Combine(Commands.WorkDir(s), ".nuansakits", "checkpoints", $"_before-{threadId}.json");
        if (!File.Exists(beforeFile)) return;
        Dictionary<string, string> before;
        try
        {
            var doc = JsonNode.Parse(File.ReadAllText(beforeFile)) as JsonObject;
            before = doc?["scripts"]?.Deserialize<Dictionary<string, string>>() ?? new();
        }
        catch { before = new(); }
        try
        {
            var after = Snapshot(s, studio);
            var diffs = new List<FileDiff>();
            foreach (var kv in before)
            {
                if (!after.TryGetValue(kv.Key, out var afterText))
                {
                    var parts = SplitPath(kv.Key);
                    diffs.Add(MakeFileDiff(kv.Key, parts, kv.Value, "", ForceStatus: "deleted"));
                }
                else if (afterText != kv.Value)
                {
                    diffs.Add(MakeFileDiff(kv.Key, SplitPath(kv.Key), kv.Value, afterText, ForceStatus: "modified"));
                }
            }
            foreach (var kv in after)
            {
                if (before.ContainsKey(kv.Key)) continue;
                diffs.Add(MakeFileDiff(kv.Key, SplitPath(kv.Key), "", kv.Value, ForceStatus: "added"));
            }
            try { File.Delete(beforeFile); } catch { }
            if (diffs.Count == 0)
            {
                bridge.Send("checkpoint://status", new JsonObject
                {
                    ["threadId"] = threadId,
                    ["status"] = "idle",
                    ["message"] = "Last turn didn't change any scripts. Parts, UI, animations and Blender work aren't diffed; only Luau sources are.",
                });
                return;
            }
            var dir = ThreadDir(s, threadId);
            Directory.CreateDirectory(dir);
            var nextId = 1;
            foreach (var f in Directory.EnumerateFiles(dir, "*.json"))
                if (int.TryParse(Path.GetFileNameWithoutExtension(f), out var n)) nextId = Math.Max(nextId, n + 1);
            var added = diffs.Count(d => d.Status == "added");
            var modified = diffs.Count(d => d.Status == "modified");
            var deleted = diffs.Count(d => d.Status == "deleted");
            var additions = diffs.Sum(d => d.Additions);
            var deletions = diffs.Sum(d => d.Deletions);
            var files = new JsonArray();
            foreach (var d in diffs)
            {
                var fo = new JsonObject
                {
                    ["key"] = d.Key,
                    ["path"] = d.Path.DeepClone(),
                    ["status"] = d.Status,
                    ["additions"] = d.Additions,
                    ["deletions"] = d.Deletions,
                    ["before"] = d.Before,
                    ["after"] = d.After,
                    ["reverted"] = false,
                    ["hunks"] = d.Hunks.DeepClone(),
                };
                files.Add(fo);
            }
            var checkpoint = new JsonObject
            {
                ["id"] = nextId,
                ["threadId"] = threadId,
                ["createdAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                ["label"] = "Agent turn",
                ["added"] = added,
                ["modified"] = modified,
                ["deleted"] = deleted,
                ["additions"] = additions,
                ["deletions"] = deletions,
                ["reverted"] = false,
                ["files"] = files,
            };
            SaveCheckpoint(s, checkpoint);
            bridge.Send("checkpoint://created", new JsonObject
            {
                ["id"] = nextId,
                ["threadId"] = threadId,
                ["added"] = added,
                ["modified"] = modified,
                ["deleted"] = deleted,
                ["additions"] = additions,
                ["deletions"] = deletions,
            });
            bridge.Send("checkpoint://status", new JsonObject
            {
                ["threadId"] = threadId,
                ["status"] = "idle",
                ["message"] = "Working: waiting for an agent turn in this thread.",
            });
        }
        catch (Exception ex)
        {
            bridge.Send("checkpoint://status", new JsonObject
            {
                ["threadId"] = threadId,
                ["status"] = "error",
                ["message"] = "Could not diff this turn: " + ex.Message,
            });
        }
    }
    static JsonArray SplitPath(string dotted)
    {
        var arr = new JsonArray();
        foreach (var p in dotted.Split('.')) arr.Add(p);
        return arr;
    }
    static FileDiff MakeFileDiff(string key, JsonArray path, string before, string after, string? ForceStatus = null)
    {
        var d = new FileDiff { Key = key, Path = path, Before = before, After = after };
        d.Status = ForceStatus ?? (before.Length == 0 ? "added" : after.Length == 0 ? "deleted" : "modified");
        var a = SplitLines(before);
        var b = SplitLines(after);
        var ops = DiffLines(a, b);
        var additions = ops.Count(o => o.kind == "add");
        var deletions = ops.Count(o => o.kind == "del");
        d.Additions = additions;
        d.Deletions = deletions;
        d.Hunks = BuildHunks(ops);
        return d;
    }
    static string[] SplitLines(string text) =>
        text.Length == 0 ? Array.Empty<string>() : text.Replace("\r\n", "\n").Split('\n');
    sealed class DiffOp
    {
        public string kind = "ctx"; // ctx | add | del
        public string text = "";
        public int? oldLine;
        public int? newLine;
    }
    static List<DiffOp> DiffLines(string[] a, string[] b)
    {
        // LCS dynamic programming capped for memory; Studio scripts are small.
        var n = a.Length;
        var m = b.Length;
        if ((long)n * m > 16_000_000)
        {
            var ops = new List<DiffOp>();
            for (var i = 0; i < n; i++) ops.Add(new DiffOp { kind = "del", text = a[i], oldLine = i + 1 });
            for (var j = 0; j < m; j++) ops.Add(new DiffOp { kind = "add", text = b[j], newLine = j + 1 });
            return ops;
        }
        var lcs = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
            for (var j = m - 1; j >= 0; j--)
                lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
        var result = new List<DiffOp>();
        int x = 0, y = 0;
        while (x < n && y < m)
        {
            if (a[x] == b[y])
            {
                result.Add(new DiffOp { kind = "ctx", text = a[x], oldLine = x + 1, newLine = y + 1 });
                x++; y++;
            }
            else if (lcs[x + 1, y] >= lcs[x, y + 1])
            {
                result.Add(new DiffOp { kind = "del", text = a[x], oldLine = x + 1 });
                x++;
            }
            else
            {
                result.Add(new DiffOp { kind = "add", text = b[y], newLine = y + 1 });
                y++;
            }
        }
        while (x < n) { result.Add(new DiffOp { kind = "del", text = a[x], oldLine = x + 1 }); x++; }
        while (y < m) { result.Add(new DiffOp { kind = "add", text = b[y], newLine = y + 1 }); y++; }
        return result;
    }
    static JsonArray BuildHunks(List<DiffOp> ops)
    {
        const int context = 3;
        var hunks = new JsonArray();
        var changed = new List<int>();
        for (var i = 0; i < ops.Count; i++) if (ops[i].kind != "ctx") changed.Add(i);
        int c = 0;
        while (c < changed.Count)
        {
            var start = Math.Max(0, changed[c] - context);
            var end = Math.Min(ops.Count - 1, changed[c] + context);
            c++;
            while (c < changed.Count && changed[c] - context <= end + 1)
            {
                end = Math.Min(ops.Count - 1, changed[c] + context);
                c++;
            }
            var slice = ops.GetRange(start, end - start + 1);
            var oldStart = slice.FirstOrDefault(o => o.oldLine != null)?.oldLine ?? 0;
            var newStart = slice.FirstOrDefault(o => o.newLine != null)?.newLine ?? 0;
            var oldCount = slice.Count(o => o.oldLine != null);
            var newCount = slice.Count(o => o.newLine != null);
            var lines = new JsonArray();
            foreach (var o in slice)
            {
                var lo = new JsonObject { ["kind"] = o.kind, ["text"] = o.text };
                if (o.oldLine != null) lo["old"] = o.oldLine;
                if (o.newLine != null) lo["new"] = o.newLine;
                lines.Add(lo);
            }
            hunks.Add(new JsonObject
            {
                ["header"] = $"@@ -{oldStart},{oldCount} +{newStart},{newCount} @@",
                ["lines"] = lines,
            });
        }
        return hunks;
    }
}
/// <summary>
/// Blender helper shared by avatar export and OBJ attach. Uses the bundled
/// `nk_roblox.py` and the exact `--python-expr` entry point recovered from
/// `src\avatar.rs`.
/// </summary>
public static class Blender
{
    public static (string? RelativeGlb, string? Error) BuildAvatar(AppState s, string rigJson, string id, Action<string>? progress = null)
    {
        var work = Commands.WorkDir(s);
        var outDir = Path.Combine(work, "models", "avatars");
        Directory.CreateDirectory(outDir);
        var blend = Path.Combine(outDir, id + ".blend");
        var glb = Path.Combine(outDir, id + ".glb");
        try { if (File.Exists(blend)) File.Delete(blend); } catch { }
        try { if (File.Exists(glb)) File.Delete(glb); } catch { }
        var blender = Setup.BlenderPath(s);
        if (blender.Length == 0)
            return (null, "Blender isn't installed (or set its path in Settings \u2192 Roblox Studio)");
        Workspace.Seed(s);
        var helperDir = Path.Combine(work, ".nuansakits", "blender");
        progress?.Invoke("Building the Blender model\u2026");
        var expr = "import sys\n" +
                   $"sys.path.insert(0, r'{helperDir}')\n" +
                   "import nk_roblox as nk\n" +
                   $"nk.build_avatar_file(r'{rigJson}', r'{blend}', r'{glb}')";
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = blender,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("--background");
        psi.ArgumentList.Add("--factory-startup");
        psi.ArgumentList.Add("--python-expr");
        psi.ArgumentList.Add(expr);
        System.Diagnostics.Process? proc = null;
        try
        {
            proc = System.Diagnostics.Process.Start(psi);
            if (proc == null) return (null, "Could not start Blender: process did not start");
            var stdout = proc.StandardOutput.ReadToEndAsync();
            var stderr = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(180_000))
            {
                try { proc.Kill(true); } catch { }
                return (null, "Blender took too long");
            }
            proc.WaitForExit();
            var outText = stdout.GetAwaiter().GetResult();
            var errText = stderr.GetAwaiter().GetResult();
            if (proc.ExitCode != 0 || !File.Exists(glb))
            {
                var detail = (errText + "\n" + outText).Trim();
                if (detail.Length > 4000) detail = detail[^4000..];
                return (null, "Blender build failed:\n" + detail);
            }
            return ("models/avatars/" + id + ".glb", null);
        }
        catch (Exception ex)
        {
            try { if (proc is { HasExited: false }) proc.Kill(true); } catch { }
            return (null, "Could not start Blender: " + ex.Message);
        }
    }
}
/// <summary>
/// Avatar export (`src\avatar.rs`, `src\objattach.rs`, `src\rigs.rs`). Geometry
/// comes from the recovered Studio scripts `avatar_export_parts.luau` and
/// `avatar_export_mesh.luau`; the resulting rig is saved in
/// `.nuansakits/rigs/<id>.json` and mirrored into a Blender model when available.
/// </summary>
public static class Avatar
{
    static string RigDir(AppState s) => Path.Combine(Commands.WorkDir(s), ".nuansakits", "rigs");
    public static JsonArray Candidates(AppState s)
    {
        var studio = Studio.Active;
        if (studio == null) return new JsonArray();
        var script = Luau.ByName("avatar_candidates");
        var result = studio.Call("execute_luau", new JsonObject { ["code"] = script });
        return Luau.UnwrapArray(result) ?? new JsonArray();
    }
    public static JsonObject Export(AppState s, string modelPath, string label, TauriBridge? bridge = null)
    {
        var name = label.Trim();
        if (modelPath.Trim().Length == 0) throw BridgeError.Err("Pick a model first");
        if (name.Length == 0) throw BridgeError.Err("Give the rig a name");
        var id = Serde.Slug(name);
        if (id.Length == 0) throw BridgeError.Err("Give the rig a name");
        if (id == "r6" || id == "r15")
            throw BridgeError.Err("Pick a different name (R6 and R15 are the built-in blocky rigs)");
        var studio = Studio.Active ?? throw BridgeError.Err("No Studio place is open.");
        bridge?.Send("avatar://progress", $"Reading the rig of {modelPath}\u2026");
        var rigScript = Luau.ByName("rig_capture", new Dictionary<string, string>
        {
            ["__MODE__"] = Luau.Quoted("model"),
            ["__PATH__"] = Luau.Quoted(modelPath),
            ["__LABEL__"] = Luau.Quoted(name),
        });
        var rigRaw = studio.Call("execute_luau", new JsonObject { ["code"] = rigScript });
        var rig = Luau.Unwrap(rigRaw);
        if (rig == null) throw BridgeError.Err("Rig parse failed: no rig output");
        if (!rig.ContainsKey("name") || Json.Str(rig, "name").Length == 0) rig["name"] = name;
        var partsScript = Luau.ByName("avatar_export_parts", new Dictionary<string, string>
        {
            ["__PATH__"] = Luau.Quoted(modelPath),
        });
        var partsRaw = studio.Call("execute_luau", new JsonObject { ["code"] = partsScript });
        var partsObj = Luau.Unwrap(partsRaw);
        if (partsObj == null) throw BridgeError.Err("Part list parse failed: no part output");
        var items = partsObj["items"] as JsonArray ?? new JsonArray();
        var meshes = new JsonArray();
        var real = 0;
        var proxy = 0;
        foreach (var node in items)
        {
            if (node is not JsonObject item) continue;
            var index = Json.Long(item, "index");
            var itemName = Json.Str(item, "name", "Part");
            var kind = Json.Str(item, "kind", "block");
            var mesh = new JsonObject
            {
                ["bone"] = Json.Str(item, "bone"),
                ["name"] = itemName,
                ["size"] = item["size"]?.DeepClone() ?? new JsonArray(),
                ["color"] = item["color"]?.DeepClone() ?? new JsonArray { 0.8, 0.8, 0.8 },
                ["cf"] = item["cf"]?.DeepClone() ?? new JsonArray(),
                ["world"] = item["world"]?.DeepClone(),
                ["shape"] = kind,
                ["special"] = item["special"]?.DeepClone(),
                ["material"] = Json.Str(item, "material"),
                ["accessory"] = Json.Bool(item, "accessory"),
                ["fromObj"] = false,
            };
            if (kind == "mesh")
            {
                var meshScript = Luau.ByName("avatar_export_mesh", new Dictionary<string, string>
                {
                    ["__PATH__"] = Luau.Quoted(modelPath),
                    ["__INDEX__"] = index.ToString(CultureInfo.InvariantCulture),
                });
                var meshRaw = studio.Call("execute_luau", new JsonObject { ["code"] = meshScript });
                var geom = Luau.Unwrap(meshRaw);
                if (geom == null)
                {
                    mesh["denied"] = true;
                    mesh["reason"] = "No geometry";
                }
                else if (Json.Bool(geom, "denied"))
                {
                    mesh["denied"] = true;
                    mesh["reason"] = Json.Str(geom, "reason");
                }
                else
                {
                    mesh["verts"] = geom["verts"]?.DeepClone() ?? new JsonArray();
                    mesh["idx"] = geom["idx"]?.DeepClone() ?? new JsonArray();
                    mesh["uvs"] = geom["uvs"]?.DeepClone() ?? new JsonArray();
                    mesh["uvOrigin"] = "top";
                    mesh["denied"] = false;
                    var vc = (geom["verts"] as JsonArray)?.Count ?? 0;
                    if (vc > 0) real++;
                }
            }
            if (!Json.Bool(mesh, "denied") && (mesh["verts"] is not JsonArray va || va.Count == 0)) proxy++;
            if (Json.Bool(mesh, "denied")) proxy++;
            meshes.Add(mesh);
        }
        rig["meshes"] = meshes;
        rig["name"] = name;
        if (!rig.ContainsKey("rigType")) rig["rigType"] = "Custom";
        rig["id"] = id;
        rig["builtin"] = false;
        Directory.CreateDirectory(RigDir(s));
        var rigPath = Path.Combine(RigDir(s), id + ".json");
        File.WriteAllText(rigPath, rig.ToString(), new UTF8Encoding(false));
        var (glb, blenderError) = Blender.BuildAvatar(s, rigPath, id, msg => bridge?.Send("avatar://progress", msg));
        return new JsonObject
        {
            ["id"] = id,
            ["name"] = name,
            ["realMeshes"] = real,
            ["proxyMeshes"] = proxy,
            ["glb"] = glb,
            ["blenderError"] = blenderError,
        };
    }
    public static JsonObject AttachObj(AppState s, string id, string objPath, TauriBridge? bridge = null)
    {
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(objPath))
            throw BridgeError.Err("usage: nuansakits --attach-obj <avatar-id> <file.obj>");
        var rigPath = Path.Combine(RigDir(s), id + ".json");
        if (!File.Exists(rigPath))
            throw BridgeError.Err("No imported avatar called \"" + id + "\"");
        var rig = JsonNode.Parse(File.ReadAllText(rigPath)) as JsonObject ?? throw BridgeError.Err("Rig parse failed: empty");
        if (rig["meshes"] is not JsonArray meshes || meshes.Count == 0)
            throw BridgeError.Err("This rig has no avatar meshes. Import the model from Studio first (Assets \u2192 Animations \u2192 Import).");
        if (!meshes.OfType<JsonObject>().Any(m => m["world"] is JsonArray))
            throw BridgeError.Err("This avatar was imported before world positions were recorded. Import it again, then attach the OBJ.");
        if (!File.Exists(objPath))
            throw BridgeError.Err("usage: nuansakits --attach-obj <avatar-id> <file.obj>");
        bridge?.Send("avatar://progress", "Matching OBJ groups to body parts\u2026");
        ObjDocument doc;
        try { doc = ObjParser.Parse(objPath); }
        catch (Exception ex) { throw BridgeError.Err("Can't read OBJ: " + ex.Message); }
        var meshList = meshes.OfType<JsonObject>().ToList();
        var used = new System.Collections.Generic.HashSet<JsonObject>();
        var matched = 0;
        var groupsTotal = doc.Groups.Count;
        foreach (var group in doc.Groups)
        {
            if (group.Vertices.Count < 3 || group.Indices.Count < 3) continue;
            var target = MatchMesh(group, meshList, used);
            if (target == null) continue;
            var world = ParseCf(target["world"] as JsonArray);
            var localVerts = new JsonArray();
            for (var i = 0; i + 2 < group.Vertices.Count; i += 3)
            {
                var p = world.InverseTransformPoint(group.Vertices[i], group.Vertices[i + 1], group.Vertices[i + 2]);
                localVerts.Add(Math.Round(p.x, 4));
                localVerts.Add(Math.Round(p.y, 4));
                localVerts.Add(Math.Round(p.z, 4));
            }
            var idx = new JsonArray();
            foreach (var i in group.Indices) idx.Add(i);
            var uvs = new JsonArray();
            foreach (var uv in group.Uvs)
            {
                uvs.Add(Math.Round(uv.U, 4));
                uvs.Add(Math.Round(uv.V, 4));
            }
            target["verts"] = localVerts;
            target["idx"] = idx;
            target["uvs"] = uvs;
            target["uvOrigin"] = "bottom";
            target["denied"] = false;
            target["fromObj"] = true;
            target["fromObjMesh"] = group.Name;
            if (group.TextureFile != null)
            {
                target["textureFile"] = group.TextureFile;
                try
                {
                    var bytes = File.ReadAllBytes(group.TextureFile);
                    var mime = Assets.Mime(group.TextureFile);
                    target["texture"] = $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
                }
                catch { }
            }
            if (!string.IsNullOrEmpty(group.Material)) target["material"] = group.Material;
            used.Add(target);
            matched++;
        }
        var stillStandIns = meshList.Count(m =>
        {
            if (Json.Bool(m, "denied")) return true;
            return m["verts"] is not JsonArray v || v.Count == 0;
        });
        rig["meshes"] = meshes;
        File.WriteAllText(rigPath, rig.ToJsonString(), new UTF8Encoding(false));
        var (glb, blenderError) = Blender.BuildAvatar(s, rigPath, id, msg => bridge?.Send("avatar://progress", msg));
        return new JsonObject
        {
            ["matched"] = matched,
            ["groups"] = groupsTotal,
            ["stillStandIns"] = stillStandIns,
            ["glb"] = glb,
            ["blenderError"] = blenderError,
        };
    }
    static JsonObject? MatchMesh(ObjGroup group, List<JsonObject> meshes, System.Collections.Generic.HashSet<JsonObject> used)
    {
        var gname = Norm(group.Name);
        JsonObject? best = null;
        var bestScore = double.MaxValue;
        foreach (var m in meshes)
        {
            if (used.Contains(m)) continue;
            var mname = Norm(Json.Str(m, "name"));
            var bone = Norm(Json.Str(m, "bone"));
            double score = double.MaxValue;
            if (gname.Length > 0)
            {
                if (gname == mname || gname == bone) score = 0;
                else if (gname.EndsWith("." + mname) || gname.EndsWith("_" + mname) || gname.Contains(mname) || (bone.Length > 0 && (gname.EndsWith(bone) || gname.Contains(bone)))) score = 1;
                else if (mname.Length > 0 && mname.Contains(gname)) score = 2;
            }
            if (score > 2 && group.Vertices.Count >= 3)
            {
                // fall back to bounding-box centre against the recorded world CFrame.
                var world = ParseCf(m["world"] as JsonArray);
                var cx = 0.0; var cy = 0.0; var cz = 0.0; var n = group.Vertices.Count / 3;
                for (var i = 0; i < n; i++)
                {
                    cx += group.Vertices[i * 3]; cy += group.Vertices[i * 3 + 1]; cz += group.Vertices[i * 3 + 2];
                }
                if (n > 0) { cx /= n; cy /= n; cz /= n; }
                var dist = Math.Sqrt((cx - world.x) * (cx - world.x) + (cy - world.y) * (cy - world.y) + (cz - world.z) * (cz - world.z));
                var size = m["size"] as JsonArray;
                var diag = size is { Count: >= 3 }
                    ? Math.Sqrt(Math.Pow((double)size[0]!, 2) + Math.Pow((double)size[1]!, 2) + Math.Pow((double)size[2]!, 2))
                    : 1.0;
                if (dist <= Math.Max(diag * 0.75, 1.5)) score = 3 + dist;
            }
            if (score < bestScore)
            {
                bestScore = score;
                best = m;
            }
        }
        return bestScore < 3 + 100 ? best : null;
    }
    static string Norm(string value) =>
        new string(value.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
    // ---- CFrame math ---------------------------------------------------------
    public readonly struct Cf
    {
        public readonly double x, y, z;
        public readonly double r00, r01, r02, r10, r11, r12, r20, r21, r22;
        public Cf(double[] c)
        {
            x = c[0]; y = c[1]; z = c[2];
            r00 = c[3]; r01 = c[4]; r02 = c[5];
            r10 = c[6]; r11 = c[7]; r12 = c[8];
            r20 = c[9]; r21 = c[10]; r22 = c[11];
        }
        public (double x, double y, double z) InverseTransformPoint(double px, double py, double pz)
        {
            var dx = px - x; var dy = py - y; var dz = pz - z;
            return (
                r00 * dx + r10 * dy + r20 * dz,
                r01 * dx + r11 * dy + r21 * dz,
                r02 * dx + r12 * dy + r22 * dz);
        }
    }
    static Cf ParseCf(JsonArray? arr)
    {
        var vals = new double[12];
        if (arr == null) { vals[3] = 1; vals[7] = 1; vals[11] = 1; return new Cf(vals); }
        for (var i = 0; i < 12 && i < arr.Count; i++)
            vals[i] = arr[i] == null ? 0 : (double)arr[i]!;
        return new Cf(vals);
    }
}
public sealed class ObjGroup
{
    public string Name = "";
    public string Material = "";
    public string? TextureFile;
    public readonly List<double> Vertices = new();
    public readonly List<int> Indices = new();
    public readonly List<(double U, double V)> Uvs = new();
}
public sealed class ObjDocument
{
    public List<ObjGroup> Groups { get; } = new();
}
public static class ObjParser
{
    public static ObjDocument Parse(string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        var verts = new List<(double X, double Y, double Z)>();
        var uvs = new List<(double U, double V)>();
        var doc = new ObjDocument();
        ObjGroup? current = null;
        var pendingName = "";
        var materials = new Dictionary<string, string>(StringComparer.Ordinal);
        var mtlTextures = new Dictionary<string, string>(StringComparer.Ordinal);
        var lineNo = 0;
        foreach (var rawLine in File.ReadLines(path))
        {
            lineNo++;
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;
            switch (parts[0])
            {
                case "v":
                    if (parts.Length >= 4)
                        verts.Add((D(parts[1]), D(parts[2]), D(parts[3])));
                    break;
                case "vt":
                    if (parts.Length >= 3)
                        uvs.Add((D(parts[1]), D(parts[2])));
                    break;
                case "mtllib":
                    if (parts.Length >= 2)
                    {
                        var mtl = Path.Combine(dir, string.Join(" ", parts.Skip(1)));
                        if (File.Exists(mtl)) ParseMtl(mtl, dir, mtlTextures);
                    }
                    break;
                case "usemtl":
                    if (parts.Length >= 2 && current != null)
                    {
                        current.Material = string.Join(" ", parts.Skip(1));
                        if (mtlTextures.TryGetValue(current.Material, out var tex)) current.TextureFile = tex;
                    }
                    break;
                case "o":
                case "g":
                    pendingName = parts.Length >= 2 ? string.Join(" ", parts.Skip(1)) : "";
                    current = null;
                    break;
                case "f":
                    if (parts.Length < 4) break;
                    if (current == null)
                    {
                        current = new ObjGroup { Name = pendingName.Length > 0 ? pendingName : "group" + (doc.Groups.Count + 1) };
                        doc.Groups.Add(current);
                        pendingName = "";
                    }
                    var faceIdx = new List<int>();
                    for (var i = 1; i < parts.Length; i++)
                    {
                        var comps = parts[i].Split('/');
                        if (comps.Length == 0 || comps[0].Length == 0) continue;
                        var vi = int.Parse(comps[0], CultureInfo.InvariantCulture);
                        if (vi < 0) vi = verts.Count + vi; else vi -= 1;
                        if (vi < 0 || vi >= verts.Count) throw new InvalidDataException($"bad vertex index on line {lineNo}");
                        var ti = -1;
                        if (comps.Length >= 2 && comps[1].Length > 0)
                        {
                            ti = int.Parse(comps[1], CultureInfo.InvariantCulture);
                            if (ti < 0) ti = uvs.Count + ti; else ti -= 1;
                        }
                        faceIdx.Add(current.Vertices.Count / 3);
                        var v = verts[vi];
                        current.Vertices.Add(v.X);
                        current.Vertices.Add(v.Y);
                        current.Vertices.Add(v.Z);
                        if (ti >= 0 && ti < uvs.Count) current.Uvs.Add(uvs[ti]);
                        else current.Uvs.Add((0, 0));
                    }
                    if (faceIdx.Count >= 3)
                    {
                        for (var i = 1; i + 1 < faceIdx.Count; i++)
                        {
                            current.Indices.Add(faceIdx[0]);
                            current.Indices.Add(faceIdx[i]);
                            current.Indices.Add(faceIdx[i + 1]);
                        }
                    }
                    break;
            }
        }
        // If the file has no mtl reference, look for a sibling texture with the same stem.
        var stem = Path.GetFileNameWithoutExtension(path);
        foreach (var g in doc.Groups)
        {
            if (g.TextureFile != null) continue;
            if (g.Material.Length > 0 && mtlTextures.TryGetValue(g.Material, out var matTex))
            {
                g.TextureFile = matTex;
                continue;
            }
            foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".webp" })
            {
                var sibling = Path.Combine(dir, stem + ext);
                if (File.Exists(sibling)) { g.TextureFile = sibling; break; }
            }
        }
        return doc;
    }
    static double D(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
    static void ParseMtl(string mtlPath, string objDir, Dictionary<string, string> textures)
    {
        string? current = null;
        foreach (var raw in File.ReadLines(mtlPath))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;
            if (parts[0] == "newmtl" && parts.Length >= 2)
            {
                current = string.Join(" ", parts.Skip(1));
            }
            else if ((parts[0] == "map_Kd" || parts[0] == "map_Ka") && current != null && parts.Length >= 2)
            {
                var tex = string.Join(" ", parts.Skip(1)).Trim('"');
                var full = Path.IsPathRooted(tex) ? tex : Path.Combine(objDir, tex);
                if (File.Exists(full) && !textures.ContainsKey(current)) textures[current] = full;
            }
        }
    }
}
