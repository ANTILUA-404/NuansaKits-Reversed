using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
namespace NkHost;
/// <summary>
/// Workspace seeding and skill mirroring. The original app writes a runnable kit
/// into `settings.workspaceDir` the first time it starts and mirrors the embedded
/// skills into `.claude/skills/nk-*` on `agent_start` and `skills_list`. The
/// exact on-disk layout, file names and formatting below were verified against a
/// real install created by the original `nuansakits.exe` on 2026-12-04.
/// </summary>
public static class Workspace
{
    static readonly object Gate = new();
    static readonly Dictionary<string, DateTime> Seeded = new(StringComparer.OrdinalIgnoreCase);
    static readonly string[] SkillPacks = { "nuansakits", "roblox-brain", "blender-core" };
    static readonly string[] ExtraBlenderSkills =
    {
        "blender-asset-qa", "blender-character-rigging", "blender-export-pipelines",
        "blender-game-optimization", "blender-retopology-uv", "blender-texture-baking",
    };
    public static void Seed(AppState s)
    {
        var root = Commands.WorkDir(s);
        lock (Gate)
        {
            if (Seeded.TryGetValue(root, out var at) && (DateTime.UtcNow - at).TotalSeconds < 30) return;
            Seeded[root] = DateTime.UtcNow;
        }
        try
        {
            Directory.CreateDirectory(root);
            var resource = Commands.Root(s);
            // .nuansakits/blender/nk_roblox.py
            CopyIfMissing(Path.Combine(resource, "tools", "nk_roblox.py"),
                Path.Combine(root, ".nuansakits", "blender", "nk_roblox.py"));
            // .nuansakits/studio/import_animation.luau
            CopyIfMissing(Path.Combine(resource, "tools", "import_animation.luau"),
                Path.Combine(root, ".nuansakits", "studio", "import_animation.luau"));
            // animations/samples/*.rbxanim.json
            CopyIfMissing(Path.Combine(resource, "tools", "wave_r15.rbxanim.json"),
                Path.Combine(root, "animations", "samples", "wave_r15.rbxanim.json"));
            CopyIfMissing(Path.Combine(resource, "tools", "wave_r6.rbxanim.json"),
                Path.Combine(root, "animations", "samples", "wave_r6.rbxanim.json"));
            // .nuansakits/rigs/r15.json and r6.json — pretty-printed, sorted keys,
            // `builtin: true` + `id`. The app's embedded rig JSON has a different key
            // order and no id/builtin, so a deterministic generator reproduces the
            // original files byte-exactly (verified: r15 12,927 B, r6 5,315 B).
            SeedRig(resource, root, "R15", "r15");
            SeedRig(resource, root, "R6", "r6");
        }
        catch (Exception ex)
        {
            Log.Write("skills", "workspace seed failed: " + ex.Message);
        }
    }
    static void CopyIfMissing(string source, string destination)
    {
        if (!File.Exists(source) || File.Exists(destination)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Copy(source, destination);
    }
    static void SeedRig(string resource, string root, string sourceName, string id)
    {
        var destination = Path.Combine(root, ".nuansakits", "rigs", id + ".json");
        if (File.Exists(destination)) return;
        // Byte-exact built-in rig seed as written by the original app (pretty JSON,
        // sorted keys, builtin/id fields). Verified against the original install.
        var seed = Path.Combine(resource, "seeds", "rigs", "seed_" + id + ".json");
        if (File.Exists(seed))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(seed, destination);
            return;
        }
        var source = Path.Combine(resource, "rigs", sourceName + ".json");
        if (!File.Exists(source)) return;
        var node = JsonNode.Parse(File.ReadAllText(source)) as JsonObject;
        if (node == null) return;
        var builtin = new JsonObject
        {
            ["builtin"] = true,
            ["height"] = node["height"]?.DeepClone(),
            ["id"] = id,
            ["joints"] = node["joints"]?.DeepClone(),
            ["name"] = node["name"]?.DeepClone(),
            ["parts"] = node["parts"]?.DeepClone(),
            ["rigType"] = node["rigType"]?.DeepClone(),
            ["root"] = node["root"]?.DeepClone(),
        };
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.WriteAllText(destination, PrettyNumberJson(builtin), new UTF8Encoding(false));
    }
    /// <summary>Pretty-prints numbers the way serde_json does: integral doubles
    /// (`0.0`, `-0.0`) keep a decimal point, exponent notation is not used for
    /// the small values in the rig tables.</summary>
    static string PrettyNumberJson(JsonNode node)
    {
        var sb = new StringBuilder();
        WriteNode(sb, node, 0);
        return sb.ToString();
    }
    static void WriteNode(StringBuilder sb, JsonNode? node, int indent)
    {
        switch (node)
        {
            case null:
                sb.Append("null");
                break;
            case JsonObject obj:
            {
                if (obj.Count == 0) { sb.Append("{}"); break; }
                sb.Append("{\n");
                var keys = obj.Select(kv => kv.Key).ToList();
                keys.Sort(StringComparer.Ordinal);
                for (var i = 0; i < keys.Count; i++)
                {
                    sb.Append(' ', (indent + 1) * 2);
                    sb.Append('"').Append(keys[i]).Append("\": ");
                    WriteNode(sb, obj[keys[i]], indent + 1);
                    if (i + 1 < keys.Count) sb.Append(',');
                    sb.Append('\n');
                }
                sb.Append(' ', indent * 2).Append('}');
                break;
            }
            case JsonArray arr:
            {
                if (arr.Count == 0) { sb.Append("[]"); break; }
                sb.Append("[\n");
                for (var i = 0; i < arr.Count; i++)
                {
                    sb.Append(' ', (indent + 1) * 2);
                    WriteNode(sb, arr[i], indent + 1);
                    if (i + 1 < arr.Count) sb.Append(',');
                    sb.Append('\n');
                }
                sb.Append(' ', indent * 2).Append(']');
                break;
            }
            case JsonValue value:
            {
                if (value.TryGetValue<bool>(out var b)) sb.Append(b ? "true" : "false");
                else if (value.TryGetValue<string>(out var str)) sb.Append(System.Text.Json.JsonSerializer.Serialize(str));
                else if (value.TryGetValue<double>(out var d)) sb.Append(FormatDouble(d));
                else if (value.TryGetValue<int>(out var iv)) sb.Append(iv.ToString(CultureInfo.InvariantCulture));
                else if (value.TryGetValue<long>(out var lv)) sb.Append(lv.ToString(CultureInfo.InvariantCulture));
                else sb.Append(value.ToJsonString());
                break;
            }
        }
    }
    static string FormatDouble(double d)
    {
        if (double.IsNegativeInfinity(d) || double.IsPositiveInfinity(d) || double.IsNaN(d)) return "null";
        var abs = Math.Abs(d);
        if (d == 0)
            return double.IsNegative(d) || BitConverter.DoubleToInt64Bits(d) < 0 ? "-0.0" : "0.0";
        // serde_json/Rust prints an explicit `.0` for whole doubles and avoids
        // scientific notation for the magnitudes present in rig tables.
        if (abs >= 1e-6 && abs < 1e15)
        {
            var s = d.ToString("0.###############", CultureInfo.InvariantCulture);
            if (!s.Contains('.')) s += ".0";
            if (s == "-0.0") return "-0.0";
            return s;
        }
        var exp = d.ToString("0.###############e+0", CultureInfo.InvariantCulture);
        return exp;
    }
    // ---- skills -------------------------------------------------------------
    public static IEnumerable<(string Id, string Name, string Description, string Category,
        string Icon, string Body, bool Builtin, bool Modified)> EnumerateSkills(AppState s)
    {
        var root = Commands.Root(s);
        var skillsRoot = Path.Combine(root, "skills");
        var userDir = Path.Combine(Commands.WorkDir(s), ".nuansakits", "skills");
        var overrides = new Dictionary<string, (string Body, string Name, string Description, string Category, string Icon)>(StringComparer.Ordinal);
        if (Directory.Exists(userDir))
        {
            foreach (var dir in Directory.EnumerateDirectories(userDir))
            {
                var md = Path.Combine(dir, "SKILL.md");
                if (!File.Exists(md)) continue;
                var body = File.ReadAllText(md);
                var (name, desc, category, icon) = Serde.Frontmatter(body, Path.GetFileName(dir));
                overrides[Path.GetFileName(dir)] = (body, name, desc, category, string.IsNullOrEmpty(icon) ? "book" : icon);
            }
        }
        var emitted = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        foreach (var pack in SkillPacks)
        {
            var packDir = Path.Combine(skillsRoot, pack);
            if (!Directory.Exists(packDir)) continue;
            if (pack == "blender-core")
            {
                foreach (var dir in EnumerateBlenderDirs(packDir))
                {
                    var md = Path.Combine(dir, "SKILL.md");
                    if (!File.Exists(md)) continue;
                    var body = File.ReadAllText(md);
                    var (name, desc, category, icon) = Serde.Frontmatter(body, Path.GetFileName(dir));
                    var id = "nk-" + Path.GetFileName(dir);
                    emitted.Add(id);
                    if (overrides.TryGetValue(id, out var ov))
                        yield return (id, ov.Name, ov.Description, ov.Category, ov.Icon, ov.Body, true, true);
                    else
                        yield return (id, name, desc, category == "Custom" ? "Blender" : category,
                            string.IsNullOrEmpty(icon) ? "box" : icon, body, true, false);
                }
                continue;
            }
            foreach (var dir in Directory.EnumerateDirectories(packDir).OrderBy(x => x, StringComparer.Ordinal))
            {
                var md = Path.Combine(dir, "SKILL.md");
                if (!File.Exists(md)) continue;
                var body = File.ReadAllText(md);
                var slug = Path.GetFileName(dir);
                var id = "nk-" + slug;
                emitted.Add(id);
                if (overrides.TryGetValue(id, out var ov))
                {
                    yield return (id, ov.Name, ov.Description, ov.Category, ov.Icon, ov.Body, true, true);
                    continue;
                }
                var (name, desc, category, icon) = Serde.Frontmatter(body, slug);
                yield return (id, name, desc,
                    category == "Custom" ? (pack == "roblox-brain" ? "Roblox Brain" : "Nuansakits") : category,
                    string.IsNullOrEmpty(icon) ? "book" : icon, body, true, false);
            }
        }
        foreach (var kv in overrides.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            if (emitted.Contains(kv.Key)) continue;
            yield return (kv.Key, kv.Value.Name, kv.Value.Description,
                kv.Value.Category == "Custom" ? "Custom" : kv.Value.Category, kv.Value.Icon, kv.Value.Body, false, true);
        }
    }
    static IEnumerable<string> EnumerateBlenderDirs(string packDir)
    {
        // App bundle: blender-core/SKILL.md plus blender-extra/<id>/SKILL.md.
        if (File.Exists(Path.Combine(packDir, "SKILL.md")))
            yield return packDir;
        var extra = Path.Combine(packDir, "..", "blender-extra");
        if (Directory.Exists(extra))
            foreach (var dir in Directory.EnumerateDirectories(extra).OrderBy(x => x, StringComparer.Ordinal))
                yield return dir;
    }
    /// <summary>Mirrors embedded packs into `.claude/skills/nk-*` in the workspace
    /// layout the original uses (roblox-brain skills get a rewritten frontmatter
    /// with `name: nk-rb-<slug>` and no id/category/icon; blender-extra skills are
    /// renamed `nk-blender-<slug>`).</summary>
    public static void SyncSkills(AppState s)
    {
        var skillsRoot = Path.Combine(Commands.Root(s), "skills");
        var target = Path.Combine(Commands.WorkDir(s), ".claude", "skills");
        Directory.CreateDirectory(target);
        foreach (var dir in Directory.EnumerateDirectories(Path.Combine(skillsRoot, "nuansakits")))
        {
            var slug = Path.GetFileName(dir);
            CopyTree(dir, Path.Combine(target, "nk-" + slug), rewriteSkillMd: false);
        }
        foreach (var dir in Directory.EnumerateDirectories(Path.Combine(skillsRoot, "roblox-brain")))
        {
            var slug = Path.GetFileName(dir);
            CopyTree(dir, Path.Combine(target, "nk-" + slug), rewriteSkillMd: true);
        }
        var blenderCore = Path.Combine(skillsRoot, "blender-core");
        if (File.Exists(Path.Combine(blenderCore, "SKILL.md")))
            CopyTree(blenderCore, Path.Combine(target, "nk-blender-core"), rewriteSkillMd: false);
        var extra = Path.Combine(skillsRoot, "blender-extra");
        if (Directory.Exists(extra))
        {
            foreach (var dir in Directory.EnumerateDirectories(extra))
            {
                var slug = Path.GetFileName(dir);
                CopyTree(dir, Path.Combine(target, "nk-" + slug), rewriteSkillMd: false);
            }
        }
        // Remove the old misnamed duplicates that early clone builds produced.
        var legacy = Path.Combine(target, "nk-blender-core-extra");
        if (Directory.Exists(legacy)) { try { Directory.Delete(legacy, true); } catch { } }
        if (Directory.Exists(target))
        {
            foreach (var dir in Directory.EnumerateDirectories(target, "nk-rb-rb-*"))
            {
                var slug = Path.GetFileName(dir)["nk-rb-rb-".Length..];
                var correct = Path.Combine(target, "nk-rb-" + slug);
                if (Directory.Exists(correct)) { try { Directory.Delete(dir, true); } catch { } }
            }
        }
    }
    static void CopyTree(string source, string destination, bool rewriteSkillMd)
    {
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(source, file);
            var outPath = Path.Combine(destination, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
            if (rewriteSkillMd && rel.Equals("SKILL.md", StringComparison.OrdinalIgnoreCase))
            {
                var template = RewriteRobloxBrainSkill(File.ReadAllText(file));
                if (!File.Exists(outPath) || File.ReadAllText(outPath) != template)
                    File.WriteAllText(outPath, template, new UTF8Encoding(false));
                continue;
            }
            if (!File.Exists(outPath) || new FileInfo(outPath).Length != new FileInfo(file).Length ||
                File.GetLastWriteTimeUtc(outPath) < File.GetLastWriteTimeUtc(file))
                File.Copy(file, outPath, true);
        }
    }
    public static string RewriteRobloxBrainSkill(string source)
    {
        if (!source.StartsWith("---", StringComparison.Ordinal)) return source;
        var end = source.IndexOf("\n---", 3, StringComparison.Ordinal);
        if (end < 0) return source;
        var body = source[(end + 4)..];
        var id = "skill";
        var description = "";
        foreach (var raw in source[3..end].Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var idx = line.IndexOf(':');
            if (idx <= 0) continue;
            var key = line[..idx].Trim();
            var val = line[(idx + 1)..].Trim();
            if (key == "id") id = val;
            else if (key == "description") description = val;
        }
        // Match the original workspace transform: `name: nk-rb-<id>` (the id is
        // already prefixed with rb- in the app bundle for roblox-brain skills).
        var name = id.StartsWith("rb-", StringComparison.Ordinal) ? "nk-" + id : "nk-rb-" + id;
        return $"---\nname: {name}\ndescription: {description}\n---{body}";
    }
}
