using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
namespace NkHost;
/// <summary>
/// Skills: embedded packs shipped with the app (`skills/nuansakits`, `skills/roblox-brain`,
/// `skills/blender-core`) mirrored to the workspace `<workspace>/.claude/skills/nk-*`
/// exactly like the verified install layout on disk, plus user skills stored in
/// `<workspace>/.nuansakits/skills`.
/// </summary>
public static class Skills
{
    static readonly string[] Packs = { "nuansakits", "roblox-brain", "blender-core" };
    static string UserDir(AppState s) => Path.Combine(Commands.WorkDir(s), ".nuansakits", "skills");
    static string ClaudeDir(AppState s) => Path.Combine(Commands.WorkDir(s), ".claude", "skills");
    public static JsonArray List(AppState s)
    {
        var arr = new JsonArray();
        SyncBuiltins(s);
        var disabled = new HashSet<string>(StringComparer.Ordinal);
        if (Json.Arr(s.Settings, "disabledSkills") is JsonArray d)
            foreach (var n in d)
                if (n is JsonValue v && v.TryGetValue<string>(out var id)) disabled.Add(id);
        foreach (var entry in Workspace.EnumerateSkills(s))
        {
            var (id, name, description, category, icon, body, builtin, modified) = entry;
            arr.Add(new JsonObject
            {
                ["id"] = id,
                ["name"] = name,
                ["description"] = description,
                ["category"] = category,
                ["icon"] = icon,
                ["body"] = body,
                ["builtin"] = builtin,
                ["modified"] = modified,
                ["enabled"] = !disabled.Contains(id),
            });
        }
        return arr;
    }
    /// <summary>Mirrors the embedded skill packs into the workspace so the agent CLIs
    /// (Claude Code, Codex, Antigravity) discover them. Matches the on-disk layout.</summary>
    public static void SyncBuiltins(AppState s)
    {
        try { Workspace.SyncSkills(s); }
        catch (Exception ex) { Log.Write("skills", "skill sync failed: " + ex.Message); }
    }
    public static object? Save(AppState s, JsonObject? skill)
    {
        if (skill == null) throw BridgeError.Err("skill is required");
        var id = Json.Str(skill, "id");
        if (id.Length == 0) id = "nk-" + Serde.Slug(Json.Str(skill, "name"));
        if (!Regex.IsMatch(id, "^[a-z0-9-]{1,40}$"))
            throw BridgeError.Err("Skill id must be lowercase letters, digits and dashes (max 40).");
        var name = Json.Str(skill, "name");
        var description = Json.Str(skill, "description");
        if (name.Length == 0 || description.Length == 0)
            throw BridgeError.Err("A skill needs a name and a description.");
        var body = Json.Str(skill, "body");
        if (body.Length == 0)
        {
            body = $"---\nname: {name}\ndescription: {description}\n---\n\n# {name}\n\n{description}\n";
        }
        var dir = Path.Combine(UserDir(s), id);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "SKILL.md"), body, new UTF8Encoding(false));
        skill["id"] = id;
        skill["body"] = body;
        return skill;
    }
    public static object? Delete(AppState s, string id)
    {
        var dir = Path.Combine(UserDir(s), id);
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        var mirrored = Path.Combine(ClaudeDir(s), id);
        if (Directory.Exists(mirrored)) Directory.Delete(mirrored, true);
        return null;
    }
    public static object? SetEnabled(AppState s, string id, bool enabled)
    {
        var list = s.Settings["disabledSkills"] as JsonArray ?? new JsonArray();
        var keep = new JsonArray();
        foreach (var n in list)
        {
            if (n is JsonValue v && v.TryGetValue<string>(out var vv) && vv == id) continue;
            keep.Add(n?.DeepClone());
        }
        if (!enabled) keep.Add(id);
        s.Settings["disabledSkills"] = keep;
        SettingsStore.Save(s, s.Settings);
        return null;
    }
    public static JsonArray ScanFolder(AppState s, string path)
    {
        var arr = new JsonArray();
        if (!Directory.Exists(path)) throw BridgeError.Err($"{path} is not a folder");
        foreach (var dir in Directory.EnumerateDirectories(path))
        {
            var md = Path.Combine(dir, "SKILL.md");
            if (!File.Exists(md)) continue;
            var body = File.ReadAllText(md);
            var (name, description, category, icon) = Serde.Frontmatter(body, Path.GetFileName(dir));
            arr.Add(new JsonObject
            {
                ["skill"] = Serde.Skill(Path.GetFileName(dir), name, description, category,
                    string.IsNullOrEmpty(icon) ? "book" : icon, body, false),
                ["source"] = md,
            });
        }
        return arr;
    }
    public static JsonArray FetchUrl(AppState s, string url)
    {
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            throw BridgeError.Err("Use an https:// link.");
        var arr = new JsonArray();
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("NuansaKits/0.1");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            if (url.Contains("github.com/") && !url.Contains("/raw/"))
            {
                var m = Regex.Match(url, @"github\.com/([^/]+)/([^/]+)")
                    ?? throw BridgeError.Err("Use an https:// link.");
                var owner = m.Groups[1].Value;
                var repo = m.Groups[2].Value.Replace(".git", "");
                var latest = http.GetStringAsync($"https://api.github.com/repos/{owner}/{repo}/releases/latest").GetAwaiter().GetResult();
                var release = JsonNode.Parse(latest) as JsonObject;
                var tag = Json.Str(release ?? new JsonObject(), "tag_name");
                var assets = release?["assets"] as JsonArray ?? new JsonArray();
                foreach (var asset in assets)
                {
                    if (asset is not JsonObject ao) continue;
                    var dl = Json.Str(ao, "browser_download_url");
                    if (!dl.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                    var bytes = http.GetByteArrayAsync(dl).GetAwaiter().GetResult();
                    foreach (var skill in ReadZipSkills(bytes)) arr.Add(skill);
                }
                if (arr.Count == 0)
                    throw BridgeError.Err($"No skill bundle in {repo} {tag}");
                return arr;
            }
            var text = http.GetStringAsync(url).GetAwaiter().GetResult();
            var (name, description, category, icon) = Serde.Frontmatter(text, "imported-skill");
            arr.Add(new JsonObject
            {
                ["skill"] = Serde.Skill(Serde.Slug(name), name, description, category,
                    string.IsNullOrEmpty(icon) ? "book" : icon, text, false),
                ["source"] = url,
            });
        }
        catch (HttpRequestException)
        {
            throw BridgeError.Err("GitHub didn't find that repository (it may be private).");
        }
        return arr;
    }
    static IEnumerable<JsonObject> ReadZipSkills(byte[] zip)
    {
        using var ms = new MemoryStream(zip);
        using var archive = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Read);
        foreach (var entry in archive.Entries)
        {
            if (!entry.FullName.EndsWith("SKILL.md", StringComparison.OrdinalIgnoreCase)) continue;
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            var body = reader.ReadToEnd();
            var folder = entry.FullName.Split('/').Length > 1
                ? entry.FullName.Split('/')[^2]
                : Serde.Slug(entry.FullName);
            var (name, description, category, icon) = Serde.Frontmatter(body, folder);
            var problem = description.Length == 0
                ? "No description: add one so the agent knows when to use it." : null;
            yield return new JsonObject
            {
                ["skill"] = Serde.Skill(Serde.Slug(name), name, description, category,
                    string.IsNullOrEmpty(icon) ? "book" : icon, body, false),
                ["source"] = entry.FullName,
                ["problem"] = problem,
            };
        }
    }
    public static JsonArray Import(AppState s, JsonArray? skills)
    {
        var arr = new JsonArray();
        if (skills == null) return arr;
        foreach (var node in skills)
        {
            if (node is not JsonObject wrapper) continue;
            var skill = wrapper["skill"] as JsonObject ?? wrapper;
            arr.Add(Save(s, (JsonObject)skill.DeepClone())!);
        }
        return arr;
    }
}
public static class Log
{
    static readonly object Gate = new();
    public static void Write(string scope, string message)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "dev.nuansakits.ade", "logs");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"{scope}-{DateTime.Now:yyyy-MM-dd}.log");
            lock (Gate)
                File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
        }
        catch { }
    }
}
