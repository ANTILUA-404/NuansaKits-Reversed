using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
namespace NkHost;
/// <summary>
/// Roblox asset endpoints recovered from the binary:
///   POST https://apis.roblox.com/assets/v1/assets           (upload v1)
///   POST https://apis.roblox.com/assets/user-auth/v1/...    (user-auth variant)
///   GET  https://assetdelivery.roblox.com/v2/assetId/{id}
///   GET  https://apis.roblox.com/asset-delivery-api/v1/assetId/{id}
///   GET  https://apis.roblox.com/api-keys/v1/introspect
///   GET  https://users.roblox.com/v1/users/authenticated
///   GET  https://groups.roblox.com/v2/users/{id}/groups/roles
/// NuansaKits sends `NuansaKits/0.1` as the User-Agent and `NuansaKits.Roblox#` as
/// the API-key prefix.
/// </summary>
public sealed class RobloxAssetApi
{
    const string AssetUpload = "https://apis.roblox.com/assets/v1/assets";
    const string UserAssetUpload = "https://apis.roblox.com/assets/user-auth/v1/assets";
    const string AssetDelivery = "https://assetdelivery.roblox.com/v2/assetId/";
    const string CloudDelivery = "https://apis.roblox.com/asset-delivery-api/v1/assetId/";
    const string IntrospectUrl = "https://apis.roblox.com/api-keys/v1/introspect";
    const string AuthenticatedUrl = "https://users.roblox.com/v1/users/authenticated";
    const string GroupsUrl = "https://groups.roblox.com/v2/users/{0}/groups/roles";
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };
    readonly string? cookie;
    readonly string? apiKey;
    readonly string? userId;
    public string LastFileName { get; private set; } = "asset.bin";
    public int LastHttpStatus { get; private set; }
    RobloxAssetApi(string? cookie, string? apiKey, string? userId)
    {
        this.cookie = cookie;
        this.apiKey = apiKey;
        this.userId = userId;
    }
    public static RobloxAssetApi For(AppState s)
    {
        var accounts = (s.Settings["accounts"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().ToList();
        var cookieAcct = accounts.FirstOrDefault(a => Json.Str(a, "kind") == "cookie");
        var keyAcct = accounts.FirstOrDefault(a => Json.Str(a, "kind") == "apikey");
        string? cookie = null;
        if (cookieAcct != null)
        {
            cookie = CredStore.ReadRaw(Json.Str(cookieAcct, "id"));
            if (cookie == null || cookie.Length == 0)
                throw BridgeError.Err("The saved cookie is missing. Remove the account and add it again.");
        }
        string? apiKey = null;
        if (keyAcct != null)
        {
            apiKey = CredStore.ReadRaw(Json.Str(keyAcct, "id"));
            if (apiKey == null || apiKey.Length == 0)
                throw BridgeError.Err("The saved API key is missing. Remove the account and add it again.");
            if (!apiKey.StartsWith("NuansaKits.Roblox#", StringComparison.Ordinal))
                apiKey = "NuansaKits.Roblox#" + apiKey;
        }
        return new RobloxAssetApi(cookie, apiKey, cookieAcct != null ? Json.Str(cookieAcct, "userId") : null);
    }
    HttpRequestMessage Request(HttpMethod method, string url)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.UserAgent.ParseAdd("NuansaKits/0.1");
        if (cookie != null)
            req.Headers.Add("Cookie", $".ROBLOSECURITY={cookie}");
        if (apiKey != null)
            req.Headers.Add("x-api-key", apiKey);
        return req;
    }
    public JsonObject? Authenticated(string? overrideCookie = null)
    {
        var req = Request(HttpMethod.Get, AuthenticatedUrl);
        if (overrideCookie != null) req.Headers.Remove("Cookie");
        if (overrideCookie != null) req.Headers.Add("Cookie", $".ROBLOSECURITY={overrideCookie}");
        using var res = Http.Send(req);
        LastHttpStatus = (int)res.StatusCode;
        if (!res.IsSuccessStatusCode) return null;
        return JsonNode.Parse(res.Content.ReadAsStringAsync().GetAwaiter().GetResult()) as JsonObject;
    }
    public JsonObject? Introspect(string key)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, IntrospectUrl)
        {
            Content = new StringContent(new JsonObject { ["apiKey"] = key }.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.UserAgent.ParseAdd("NuansaKits/0.1");
        using var res = Http.Send(req);
        if (!res.IsSuccessStatusCode) return null;
        return JsonNode.Parse(res.Content.ReadAsStringAsync().GetAwaiter().GetResult()) as JsonObject;
    }
    public JsonArray Groups(string overrideCookie, string targetUser, string ownUserId)
    {
        var id = targetUser.Length > 0 ? targetUser : ownUserId;
        using var req = Request(HttpMethod.Get, string.Format(GroupsUrl, id));
        if (overrideCookie.Length > 0)
        {
            req.Headers.Remove("Cookie");
            req.Headers.Add("Cookie", $".ROBLOSECURITY={overrideCookie}");
        }
        using var res = Http.Send(req);
        if (!res.IsSuccessStatusCode) return new JsonArray();
        var obj = JsonNode.Parse(res.Content.ReadAsStringAsync().GetAwaiter().GetResult()) as JsonObject;
        return obj?["data"] as JsonArray ?? new JsonArray();
    }
    /// <summary>Streams the asset bytes. Accepts `rbxassetid://123`, a bare id, or a
    /// roblox.com URL, exactly like the recovered `asset_download` parser.</summary>
    public byte[] Download(string input)
    {
        var id = ParseAssetId(input) ?? throw BridgeError.Err("No asset ids found. Paste ids, rbxassetid:// links or roblox.com URLs.");
        if (cookie == null && apiKey == null)
            throw BridgeError.Err("Downloading needs a cookie account or an API key. Add one in Settings \u2192 Accounts.");
        HttpRequestMessage? lastReq = null;
        HttpResponseMessage? lastRes = null;
        try
        {
            var candidates = new[] { AssetDelivery + id, CloudDelivery + id };
            foreach (var url in candidates)
            {
                using var req = Request(HttpMethod.Get, url);
                using var res = Http.Send(req);
                if (!res.IsSuccessStatusCode)
                {
                    lastReq = req;
                    lastRes = res;
                    continue;
                }
                var bytes = res.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                var name = res.Content.Headers.ContentDisposition?.FileNameStar
                           ?? res.Content.Headers.ContentDisposition?.FileName
                           ?? $"asset-{id}.bin";
                LastFileName = name.Trim('"');
                return bytes;
            }
            throw BridgeError.Err("Roblox returned no download location for this asset");
        }
        catch (HttpRequestException ex)
        {
            throw BridgeError.Err("Download failed: " + ex.Message);
        }
    }
    static string? ParseAssetId(string input)
    {
        var s = input.Trim();
        var marker = s.IndexOf("rbxassetid://", StringComparison.OrdinalIgnoreCase);
        if (marker >= 0) s = s[(marker + 13)..];
        var direct = new string(s.TakeWhile(char.IsDigit).ToArray());
        if (direct.Length > 0) return direct;
        var m = System.Text.RegularExpressions.Regex.Match(s, @"(?:assetId|assetid)[=/](\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }
    /// <summary>Parses any mix of bare ids, `rbxassetid://N` links, `asset/?id=N` and
    /// roblox.com URLs, de-duplicated in input order.</summary>
    public static List<string> ParseAssetIds(string input)
    {
        var ids = new List<string>();
        if (string.IsNullOrWhiteSpace(input)) return ids;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(input,
                     @"(?:rbxassetid://|asset/?\?[Ii][Dd]=|(?:assetId|assetid)[=/])(\d+)|(?<![\d.])(\d{5,})(?![\d.])"))
        {
            var id = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            if (id.Length > 0 && !ids.Contains(id)) ids.Add(id);
        }
        return ids;
    }
    static readonly Dictionary<int, (string Label, string Extension)> AssetTypes = new()
    {
        [1] = ("Image", ".png"),
        [3] = ("Audio", ".mp3"),
        [4] = ("Mesh", ".mesh"),
        [8] = ("Hat", ".rbxm"),
        [10] = ("Model", ".rbxm"),
        [13] = ("Decal", ".png"),
        [17] = ("Badge", ".png"),
        [18] = ("Animation", ".rbxm"),
        [24] = ("Animation", ".rbxm"),
        [38] = ("Plugin", ".rbxm"),
        [40] = ("MeshPart", ".rbxm"),
        [61] = ("EmoteAnimation", ".rbxm"),
        [62] = ("Video", ".mp4"),
    };
    /// <summary>Downloads an asset and looks up its name/type for the Downloads UI.
    /// Uses the details endpoint first so the saved file gets a friendly name.</summary>
    public (byte[] Bytes, string Type, string FileName) DownloadWithDetails(string id)
    {
        var type = "Asset";
        var name = "";
        var ext = "";
        try
        {
            using var dreq = Request(HttpMethod.Get, $"https://economy.roblox.com/v2/assets/{id}/details");
            using var dres = Http.Send(dreq);
            if (dres.IsSuccessStatusCode)
            {
                var detail = JsonNode.Parse(dres.Content.ReadAsStringAsync().GetAwaiter().GetResult()) as JsonObject;
                if (detail != null)
                {
                    name = Json.Str(detail, "Name");
                    if (int.TryParse(Json.Str(detail, "AssetTypeId"), out var tid) && AssetTypes.TryGetValue(tid, out var meta))
                    {
                        type = meta.Label;
                        ext = meta.Extension;
                    }
                }
            }
        }
        catch { }
        var bytes = Download(id);
        var baseName = SanitizeFileName(name);
        if (baseName.Length == 0) baseName = $"asset-{id}";
        if (ext.Length == 0)
        {
            var detected = SniffExtension(bytes);
            if (detected.Length == 0) detected = Path.GetExtension(LastFileName);
            if (detected == ".bin" || detected.Length == 0) detected = ".bin";
            // Models with no detected extension are usually rbxm files.
            if (detected == ".bin" && type is "Model" or "Animation" or "MeshPart") detected = ".rbxm";
            ext = detected;
        }
        if (!baseName.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) baseName += ext;
        return (bytes, type, baseName);
    }
    static string SanitizeFileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var chars = name.Trim().Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray();
        var s = new string(chars).Trim(' ', '.');
        return s.Length > 80 ? s[..80] : s;
    }
    static string SniffExtension(byte[] bytes)
    {
        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47) return ".png";
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return ".jpg";
        if (bytes.Length >= 4 && bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46) return ".webp";
        if (bytes.Length >= 4 && bytes[0] == 0x4F && bytes[1] == 0x67 && bytes[2] == 0x67 && bytes[3] == 0x53) return ".ogg";
        if (bytes.Length >= 4 && bytes[0] == 0x66 && bytes[1] == 0x4C && bytes[2] == 0x61 && bytes[3] == 0x43) return ".flac";
        if (bytes.Length >= 2 && bytes[0] == 0x49 && bytes[1] == 0x44 && bytes.Length > 3 && bytes[3] == 0x3) return ".mp3";
        if (bytes.Length >= 12 && bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46 && bytes[8] == 0x57 && bytes[9] == 0x41 && bytes[10] == 0x56 && bytes[11] == 0x45) return ".wav";
        if (bytes.Length >= 6 && bytes[0] == 0x47 && bytes[1] == 0x4C && bytes[2] == 0x54 && bytes[3] == 0x46) return ".glb";
        if (bytes.Length >= 4 && bytes[0] == 0x50 && bytes[1] == 0x4B && bytes[2] == 0x03 && bytes[3] == 0x04) return ".zip";
        var head = System.Text.Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 32)).TrimStart();
        if (head.StartsWith("<roblox", StringComparison.OrdinalIgnoreCase)) return ".rbxm";
        if (head.StartsWith("{") || head.StartsWith("[")) return ".json";
        return "";
    }
    /// <summary>Polls an Open Cloud long-running operation until it reports the
    /// created asset id.</summary>
    public string WaitOperation(string operationId)
    {
        if (operationId.Length == 0) return "";
        var url = operationId.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? operationId
            : "https://apis.roblox.com/assets/v1/" + operationId.TrimStart('/');
        for (var attempt = 0; attempt < 60; attempt++)
        {
            try
            {
                using var req = Request(HttpMethod.Get, url);
                using var res = Http.Send(req);
                if (res.IsSuccessStatusCode)
                {
                    var obj = JsonNode.Parse(res.Content.ReadAsStringAsync().GetAwaiter().GetResult()) as JsonObject;
                    var done = Json.Bool(obj ?? new JsonObject(), "done", true);
                    var response = obj?["response"] as JsonObject;
                    var assetId = response == null ? "" : Json.Str(response, "assetId");
                    if (assetId.Length == 0 && response != null)
                    {
                        var p = Json.Str(response, "path");
                        var slash = p.LastIndexOf('/');
                        if (slash >= 0) assetId = p[(slash + 1)..];
                    }
                    if (assetId.Length > 0) return assetId;
                    if (done) return "";
                }
            }
            catch { }
            System.Threading.Thread.Sleep(1000);
        }
        return "";
    }
    /// <summary>POSTs the binary to the Open Cloud asset API and returns the operation
    /// object (`{ path, operationId }`) the UI stores in uploads history.</summary>
    public JsonObject Upload(string path, string assetType, string displayName, string description)
    {
        if (apiKey == null)
            throw BridgeError.Err("Uploading needs an Open Cloud API key. Add one in Settings → Accounts.");
        if (!File.Exists(path)) throw BridgeError.Err($"asset_upload: {path} not found");
        using var form = new MultipartFormDataContent();
        var meta = new JsonObject
        {
            ["assetType"] = assetType,
            ["displayName"] = displayName,
            ["description"] = description,
            ["creationContext"] = new JsonObject
            {
                ["creator"] = new JsonObject
                {
                    ["userId"] = userId ?? "0",
                },
            },
        };
        form.Add(new StringContent(meta.ToJsonString(), Encoding.UTF8, "application/json"), "request");
        var bytes = File.ReadAllBytes(path);
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(Assets.Mime(path));
        form.Add(file, "fileContent", Path.GetFileName(path));
        using var req = Request(HttpMethod.Post, AssetUpload);
        req.Content = form;
        using var res = Http.Send(req);
        var body = res.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        if (!res.IsSuccessStatusCode) throw BridgeError.Err($"Upload failed ({(int)res.StatusCode}): {body}");
        var created = JsonNode.Parse(body) as JsonObject ?? new JsonObject();
        var operationId = Json.Str(created, "operationId");
        if (operationId.Length == 0) operationId = Json.Str(created, "path");
        if (operationId.Length == 0) throw BridgeError.Err("Roblox finished without an asset id: " + body);
        var assetId = WaitOperation(operationId);
        if (assetId.Length == 0) throw BridgeError.Err("Roblox is still processing the upload. Check Creator Dashboard in a minute.");
        created["assetId"] = assetId;
        created["operationId"] = operationId;
        return created;
    }
}
public static class RobloxUpload
{
    static string HistoryPath(AppState s) => Path.Combine(Commands.WorkDir(s), ".nuansakits", "uploads.json");
    public static JsonArray History(AppState s)
    {
        var path = HistoryPath(s);
        if (!File.Exists(path)) return new JsonArray();
        try { return JsonNode.Parse(File.ReadAllText(path)) as JsonArray ?? new JsonArray(); }
        catch { return new JsonArray(); }
    }
    public static object? SetTarget(AppState s, JsonNode? target)
    {
        s.Settings["uploadTarget"] = target?.DeepClone();
        SettingsStore.Save(s, s.Settings);
        return null;
    }
    public static object? Upload(AppState s, JsonObject a)
    {
        var rel = Json.Str(a, "path");
        var assetType = Json.Str(a, "assetType", "Model");
        var name = Json.Str(a, "displayName", Path.GetFileNameWithoutExtension(rel));
        var desc = Json.Str(a, "description");
        var full = Assets.Resolve(s, rel);
        var target = s.Settings["uploadTarget"] as JsonObject;
        var result = RobloxAssetApi.For(s).Upload(full, assetType, name, desc);
        var assetId = Json.Str(result, "assetId");
        var entry = new JsonObject
        {
            ["id"] = assetId,
            ["assetId"] = assetId,
            ["name"] = name,
            ["assetType"] = assetType,
            ["creator"] = target == null ? "" : Json.Str(target, "creatorName"),
            ["path"] = rel,
            ["displayName"] = name,
            ["description"] = desc,
            ["operationId"] = result["operationId"]?.DeepClone(),
            ["operationPath"] = result["path"]?.DeepClone(),
            ["createdAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };
        var history = History(s);
        history.Add(entry);
        var hpath = HistoryPath(s);
        Directory.CreateDirectory(Path.GetDirectoryName(hpath)!);
        File.WriteAllText(hpath, history.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        return entry;
    }
}
public static class Uploads
{
    public static JsonArray History(AppState s) => RobloxUpload.History(s);
    public static object? SetTarget(AppState s, JsonNode? target) => RobloxUpload.SetTarget(s, target);
}
