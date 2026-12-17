using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NkHost;

/// <summary>
/// `iconsets_list` / `iconset_save` / `iconset_delete` / `iconset_write_svgs`.
/// On disk: &lt;workspace&gt;/icons/&lt;slug&gt;.icons.json (one doc) and
/// &lt;workspace&gt;/icons/&lt;slug&gt;/&lt;name&gt;.svg (written by write_svgs).
/// </summary>
public static class IconSets
{
    static string Dir(AppState s) => Path.Combine(Commands.WorkDir(s), "icons");

    public static JsonArray List(AppState s)
    {
        var arr = new JsonArray();
        var dir = Dir(s);
        if (!Directory.Exists(dir)) return arr;
        foreach (var file in Directory.EnumerateFiles(dir, "*.icons.json").OrderBy(x => x, StringComparer.Ordinal))
        {
            var info = new FileInfo(file);
            arr.Add(new JsonObject
            {
                ["slug"] = Path.GetFileName(file).Replace(".icons.json", ""),
                ["path"] = Path.GetRelativePath(Commands.WorkDir(s), file).Replace('\\', '/'),
                ["modified"] = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds(),
                ["text"] = File.ReadAllText(file),
            });
        }
        return arr;
    }

    public static string Save(AppState s, string slug, string text)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(slug, "^[a-z0-9-]{1,64}$"))
            throw BridgeError.Err("Icon set slug must be lowercase letters, digits and dashes.");
        JsonNode.Parse(text);
        var dir = Dir(s);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, slug + ".icons.json"), text, new UTF8Encoding(false));
        return slug;
    }

    public static object? Delete(AppState s, string slug)
    {
        var file = Path.Combine(Dir(s), slug + ".icons.json");
        if (File.Exists(file)) File.Delete(file);
        var svgDir = Path.Combine(Dir(s), slug);
        if (Directory.Exists(svgDir)) Directory.Delete(svgDir, true);
        return null;
    }

    /// <summary>`files` is a list of `[name, svg]` pairs; returns written relative paths.</summary>
    public static JsonArray WriteSvgs(AppState s, string slug, JsonArray? files)
    {
        var arr = new JsonArray();
        if (files == null) return arr;
        var dir = Path.Combine(Dir(s), slug);
        Directory.CreateDirectory(dir);
        foreach (var entry in files)
        {
            if (entry is not JsonArray pair || pair.Count < 2) continue;
            var name = pair[0]?.GetValue<string>() ?? "";
            var svg = pair[1]?.GetValue<string>() ?? "";
            if (name.Length == 0) continue;
            var path = Path.Combine(dir, name + ".svg");
            File.WriteAllText(path, svg, new UTF8Encoding(false));
            arr.Add($"icons/{slug}/{name}.svg");
        }
        return arr;
    }
}

/// <summary>
/// Rig catalogue. Built-ins ship inside the app bundle; captured rigs live in
/// &lt;workspace&gt;/.nuansakits/rigs/&lt;id&gt;.json (verified layout).
/// </summary>
public static class Rigs
{
    static string Dir(AppState s) => Path.Combine(Commands.WorkDir(s), ".nuansakits", "rigs");

    public static JsonArray List(AppState s)
    {
        var byId = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();

        void Add(JsonObject rig, string id, bool builtin)
        {
            // The workspace cache also holds copies of the built-ins (a real install
            // ends up with r15.json/r6.json there), so de-duplicate by id and keep the
            // richest copy while reporting builtin=true for the shipped pair.
            if (byId.TryGetValue(id, out var existing))
            {
                if (builtin) existing["builtin"] = true;
                return;
            }
            rig["id"] = id;
            rig["builtin"] = builtin;
            byId[id] = rig;
            order.Add(id);
        }

        var builtin = Path.Combine(Commands.Root(s), "rigs");
        if (Directory.Exists(builtin))
        {
            foreach (var file in Directory.EnumerateFiles(builtin, "*.json").OrderBy(x => x, StringComparer.Ordinal))
            {
                if (LoadRig(file) is not JsonObject rig) continue;
                Add(rig, Path.GetFileNameWithoutExtension(file).ToLowerInvariant(), true);
            }
        }

        var dir = Dir(s);
        if (Directory.Exists(dir))
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.json").OrderBy(x => x, StringComparer.Ordinal))
            {
                if (LoadRig(file) is not JsonObject rig) continue;
                Add(rig, Path.GetFileNameWithoutExtension(file), false);
            }
        }

        var arr = new JsonArray();
        foreach (var id in order) arr.Add(byId[id]);
        return arr;
    }

    static JsonObject? LoadRig(string file)
    {
        try { return JsonNode.Parse(File.ReadAllText(file)) as JsonObject; }
        catch { return null; }
    }

    public static JsonObject Capture(AppState s, string label)
    {
        var name = label.Trim();
        if (name.Length == 0) throw BridgeError.Err("Give the rig a name");
        var id = Serde.Slug(name);
        if (id.Length == 0) throw BridgeError.Err("Give the rig a name");
        if (id == "r6" || id == "r15")
            throw BridgeError.Err("Pick a different name (R6 and R15 are built in)");
        var studio = Studio.Active;
        if (studio == null) throw BridgeError.Err("Connect Roblox Studio first.");
        var script = Luau.ByName("rig_capture", new Dictionary<string, string>
        {
            ["__MODE__"] = Luau.Quoted("player"),
            ["__PATH__"] = Luau.Quoted(""),
            ["__LABEL__"] = Luau.Quoted(name),
        });
        var result = studio.Call("execute_luau", new JsonObject { ["code"] = script });
        var json = Luau.Unwrap(result) ?? throw BridgeError.Err("Capture parse failed: no rig JSON");
        if (!json.ContainsKey("name") || Json.Str(json, "name").Length == 0) json["name"] = name;
        if (!json.ContainsKey("rigType")) json["rigType"] = "Custom";
        if (json["parts"] is not JsonArray) json["parts"] = new JsonArray();
        if (json["joints"] is not JsonArray) json["joints"] = new JsonArray();
        if (!json.ContainsKey("root")) json["root"] = "HumanoidRootPart";
        if (!json.ContainsKey("height")) json["height"] = 5.0;
        Directory.CreateDirectory(Dir(s));
        File.WriteAllText(Path.Combine(Dir(s), id + ".json"), json.ToJsonString(), new UTF8Encoding(false));
        // `rig_capture` returns the rig itself; the UI reads n.id / n.name / n.parts / n.joints.
        json["id"] = id;
        json["builtin"] = false;
        return json;
    }

    public static object? Delete(AppState s, string id)
    {
        var path = Path.Combine(Dir(s), id + ".json");
        if (!File.Exists(path)) throw BridgeError.Err("Rig not found");
        File.Delete(path);
        return null;
    }
}

/// <summary>
/// UI style sampling (`src\uistyle.rs`). `ui_style_scan` runs the recovered
/// `ui_style_scan.luau` in Studio, derives a summary, writes the markdown guide
/// plus `.nuansakits/places/<place>/ui-style.json`, and returns
/// `{key, place, scan, summary}`. `ui_style_pin` stores the pinned GUI names in
/// `settings.uiStylePins` and returns `{settings, ...style}` (the pane calls
/// `o(e); r(e.settings)`). `ui_style_get` loads the cached guide or null.
/// </summary>
public static class UiStyle
{
    static string WorkRoot(AppState s) => Commands.WorkDir(s);

    static string StatePath(AppState s, string key) =>
        Path.Combine(WorkRoot(s), ".nuansakits", "places", Serde.Slug(key), "ui-style.json");

    public static JsonObject? Get(AppState s)
    {
        var studio = Studio.Active;
        var key = studio?.PlaceName ?? "";
        if (key.Length == 0) return null;
        var path = StatePath(s, key);
        if (!File.Exists(path)) return null;
        try
        {
            if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject stored) return null;
            if (stored["scan"] == null) return null;
            var style = (JsonObject)stored.DeepClone();
            style["key"] = key;
            style["place"] = key;
            style["pins"] = PinsFor(s, key);
            style["settings"] = s.Settings;
            return style;
        }
        catch { return null; }
    }

    public static JsonArray PinsFor(AppState s, string key)
    {
        var pins = s.Settings["uiStylePins"] as JsonObject ?? new JsonObject();
        if (pins[key] is JsonArray arr) return (JsonArray)arr.DeepClone();
        // Early clone builds nested pins as {"guis": [...]}; accept both forms.
        if (pins[key] is JsonObject old && old["guis"] is JsonArray oldArr) return (JsonArray)oldArr.DeepClone();
        return new JsonArray();
    }

    public static JsonObject Scan(AppState s, bool playing)
    {
        var studio = Studio.Active ?? throw BridgeError.Err("Connect Roblox Studio first.");
        var script = Luau.ByName("ui_style_scan");
        var result = studio.Call("execute_luau", new JsonObject { ["code"] = script });
        var scan = Luau.Unwrap(result) ?? throw BridgeError.Err("UI scan failed: no output");
        var place = studio.PlaceName;
        if (place.Length == 0) place = Json.Str(scan, "place", "place");
        var summary = Summarize(s, place, scan);
        var style = new JsonObject
        {
            ["key"] = place,
            ["place"] = place,
            ["scan"] = scan.DeepClone(),
            ["summary"] = summary,
            ["updatedAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };
        var dir = Path.Combine(WorkRoot(s), ".nuansakits", "places", Serde.Slug(place));
        Directory.CreateDirectory(dir);
        File.WriteAllText(StatePath(s, place), style.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        var guide = BuildGuide(place, scan, summary);
        File.WriteAllText(Path.Combine(dir, "ui-style.md"), guide, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(WorkRoot(s), ".nuansakits", "ui-style.md"), guide, new UTF8Encoding(false));
        style["pins"] = PinsFor(s, place);
        style["settings"] = s.Settings;
        return style;
    }

    public static JsonObject Pin(AppState s, JsonArray? guis)
    {
        var studio = Studio.Active ?? throw BridgeError.Err("Connect Roblox Studio first.");
        var key = studio.PlaceName;
        if (key.Length == 0) throw BridgeError.Err("Connect Roblox Studio first.");
        var pins = s.Settings["uiStylePins"] as JsonObject ?? new JsonObject();
        if (guis == null)
        {
            pins.Remove(key);
        }
        else
        {
            pins[key] = guis.DeepClone();
        }
        s.Settings["uiStylePins"] = pins;
        SettingsStore.Save(s, s.Settings);

        var cached = Get(s);
        if (cached != null)
        {
            // Summary depends on pins (primary/builders), so recompute it and
            // rewrite the guide when the scan cache exists.
            if (cached["scan"] is JsonObject scan)
            {
                var summary = Summarize(s, key, scan);
                cached["summary"] = summary;
                cached["updatedAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var dir = Path.Combine(WorkRoot(s), ".nuansakits", "places", Serde.Slug(key));
                Directory.CreateDirectory(dir);
                File.WriteAllText(StatePath(s, key), cached.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
                var guide = BuildGuide(key, scan, summary);
                File.WriteAllText(Path.Combine(dir, "ui-style.md"), guide, new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(WorkRoot(s), ".nuansakits", "ui-style.md"), guide, new UTF8Encoding(false));
            }
            return cached;
        }
        return new JsonObject
        {
            ["key"] = key,
            ["place"] = key,
            ["pins"] = guis?.DeepClone() ?? new JsonArray(),
            ["settings"] = s.Settings,
        };
    }

    // ---- summary ------------------------------------------------------------

    static JsonObject Summarize(AppState s, string place, JsonObject scan)
    {
        var guis = (scan["guis"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().ToList();
        var pins = PinsFor(s, place).Select(x => x?.GetValue<string>() ?? "").ToHashSet(StringComparer.Ordinal);
        var builders = (scan["builders"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().ToList();

        // Primary GUIs: pinned ones first; otherwise GUIs whose dominant fonts overlap
        // each other. A place with several unrelated dominant fonts is ambiguous.
        JsonObject? Score(JsonObject gui)
        {
            var fonts = (gui["fonts"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()
                .Select(f => Json.Str(f, "value")).ToList();
            var elements = Json.Long(gui, "elements");
            return new JsonObject
            {
                ["name"] = Json.Str(gui, "name"),
                ["origin"] = Json.Str(gui, "origin"),
                ["elements"] = elements,
                ["fonts"] = new JsonArray(fonts.Select(f => (JsonNode?)f).ToArray()),
            };
        }

        var primary = new List<JsonObject>();
        if (pins.Count > 0)
        {
            foreach (var g in guis)
                if (pins.Contains(Json.Str(g, "name"))) primary.Add(g);
        }
        if (primary.Count == 0 && guis.Count > 0)
        {
            // Group by the top font + top text colour; the largest group is the look.
            string Signature(JsonObject g)
            {
                var font = (g["fonts"] as JsonArray)?.OfType<JsonObject>().Select(f => Json.Str(f, "value")).FirstOrDefault() ?? "";
                var text = (g["textColors"] as JsonArray)?.OfType<JsonObject>().Select(f => Json.Str(f, "value")).FirstOrDefault() ?? "";
                return font + "|" + text;
            }
            var groups = guis.GroupBy(Signature).OrderByDescending(g => g.Sum(x => Json.Long(x, "elements"))).ToList();
            var strongest = groups[0].ToList();
            var strongestElements = strongest.Sum(x => Json.Long(x, "elements"));
            // A second look needs real weight, not a tiny debug label.
            var rival = groups.Skip(1).FirstOrDefault(g => g.Sum(x => Json.Long(x, "elements")) >= Math.Max(8, strongestElements * 0.5));
            var chosen = rival != null && pins.Count == 0 && strongestElements < 20 ? strongest : strongest;
            primary = chosen;
        }

        var usingPins = pins.Count > 0 && primary.Any(g => pins.Contains(Json.Str(g, "name")));
        var primaryNames = new System.Collections.Generic.HashSet<string>(primary.Select(g => Json.Str(g, "name")), StringComparer.Ordinal);
        var distinctLooks = guis.Select(g =>
        {
            var font = (g["fonts"] as JsonArray)?.OfType<JsonObject>().Select(f => Json.Str(f, "value")).FirstOrDefault() ?? "";
            var text = (g["textColors"] as JsonArray)?.OfType<JsonObject>().Select(f => Json.Str(f, "value")).FirstOrDefault() ?? "";
            return font + "|" + text;
        }).Where(sig => sig != "|").Distinct().Count();
        var ambiguous = distinctLooks > 1 && !usingPins && guis.Count > 1;

        // Builders whose fonts overlap the primary look are "reuse"; others are "other look".
        var primaryFonts = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        foreach (var g in primary)
            foreach (var f in (g["fonts"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            {
                var v = Json.Str(f, "value");
                foreach (var part in v.Split(' ')) if (part.Length > 1) primaryFonts.Add(part.ToLowerInvariant());
            }
        var reuse = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in builders)
        {
            var bfonts = (b["fonts"] as JsonArray ?? new JsonArray()).Select(x => x?.GetValue<string>()?.ToLowerInvariant() ?? "").Where(x => x.Length > 0).ToList();
            if (primaryFonts.Count == 0 || bfonts.Any(f => primaryFonts.Contains(f))) reuse.Add(Json.Str(b, "path"));
        }
        if (reuse.Count == 0)
            foreach (var b in builders.Take(3)) reuse.Add(Json.Str(b, "path"));

        return new JsonObject
        {
            ["ambiguous"] = ambiguous,
            ["pinned"] = usingPins,
            ["primary"] = new JsonArray(primary.Select(g => (JsonNode?)Json.Str(g, "name")).ToArray()),
            ["primaryGuis"] = new JsonArray(primary.Select(g => (JsonNode?)Score(g)).ToArray()),
            ["builders"] = new JsonArray(reuse.Select(x => (JsonNode?)x).ToArray()),
            ["otherBuilders"] = new JsonArray(builders.Select(b => Json.Str(b, "path")).Where(p => !reuse.Contains(p)).Select(p => (JsonNode?)p).ToArray()),
            ["guiCount"] = guis.Count,
            ["elementCount"] = guis.Sum(g => Json.Long(g, "elements")),
            ["fonts"] = TopValues(primary, "fonts", 4),
            ["background"] = TopValues(primary, "background", 6),
            ["textColors"] = TopValues(primary, "textColors", 4),
            ["strokes"] = TopValues(primary, "strokes", 4),
            ["corners"] = TopValues(primary, "corners", 4),
            ["gradients"] = TopValues(primary, "gradients", 4),
            ["images"] = TopValues(primary, "images", 6),
        };
    }

    static JsonArray TopValues(List<JsonObject> guis, string field, int max)
    {
        var counts = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var g in guis)
            foreach (var item in (g[field] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            {
                var value = Json.Str(item, "value");
                if (value.Length == 0) continue;
                counts[value] = (counts.TryGetValue(value, out var c) ? c : 0) + (item["count"] == null ? 1 : (double)item["count"]!);
            }
        var arr = new JsonArray();
        foreach (var kv in counts.OrderByDescending(kv => kv.Value).Take(max))
            arr.Add(new JsonObject { ["value"] = kv.Key, ["count"] = Math.Round(kv.Value, 1) });
        return arr;
    }

    // ---- markdown guide -----------------------------------------------------

    static string BuildGuide(string place, JsonObject scan, JsonObject summary)
    {
        var sb = new StringBuilder();
        var guis = (scan["guis"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().ToList();
        var builders = (scan["builders"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().ToList();
        sb.Append("# UI style guide — ").Append(place).Append("\n\n");
        sb.Append("Generated by NuansaKits from the GUIs already in this place. ");
        sb.Append("**New UI must match this style by default** — same fonts, colours, gradients, outlines, corner radii, button shapes and layout habits — unless the user explicitly asks for a different look.\n\n");
        if (guis.Count == 0)
        {
            sb.Append("No existing UI was found yet, so there is no house style to match. Ask the user what look they want before building a big screen.\n\n");
        }
        else
        {
            var primaryNames = new HashSet<string>((summary["primary"] as JsonArray ?? new JsonArray()).Select(x => x?.GetValue<string>() ?? ""), StringComparer.Ordinal);
            sb.Append("## House style (follow this)\n\n");
            var house = guis.Where(g => primaryNames.Contains(Json.Str(g, "name"))).ToList();
            foreach (var g in house)
            {
                sb.Append("### ").Append(Json.Str(g, "name")).Append(" (").Append(Json.Str(g, "origin")).Append(")\n\n");
                AppendItems(sb, "Fonts", g["fonts"]);
                AppendItems(sb, "Backgrounds", g["background"]);
                AppendItems(sb, "Text colours", g["textColors"]);
                AppendItems(sb, "Gradients", g["gradients"]);
                AppendItems(sb, "Outlines (UIStroke)", g["strokes"]);
                AppendItems(sb, "Corner radius (scale,offset)", g["corners"]);
                AppendItems(sb, "Images used", g["images"]);
                if (g["references"] is JsonArray refs && refs.Count > 0)
                {
                    sb.Append("- Reference components:\n");
                    foreach (var r in refs.OfType<JsonObject>())
                        sb.Append("  - ").Append(Json.Str(r, "kind")).Append(": `").Append(Json.Str(r, "path")).Append("`\n");
                }
                sb.Append('\n');
            }
            if (Json.Bool(summary, "ambiguous"))
            {
                sb.Append("The place has more than one look: ask the user which to follow before building a new screen.\n\n");
            }
            var others = guis.Where(g => !primaryNames.Contains(Json.Str(g, "name"))).ToList();
            if (others.Count > 0)
            {
                sb.Append("## Other GUIs in the place (different look — do not copy unless asked)\n\n");
                foreach (var g in others)
                    sb.Append("- **").Append(Json.Str(g, "name")).Append("** (").Append(Json.Str(g, "origin")).Append(", ")
                      .Append(Json.Long(g, "elements")).Append(" elements): fonts ")
                      .Append(JoinValues(g["fonts"])).Append(", backgrounds ").Append(JoinValues(g["background"])).Append('\n');
                sb.Append('\n');
            }
        }
        if (builders.Count > 0)
        {
            var reuse = new HashSet<string>((summary["builders"] as JsonArray ?? new JsonArray()).Select(x => x?.GetValue<string>() ?? ""), StringComparer.Ordinal);
            var sameLook = builders.Where(b => reuse.Contains(Json.Str(b, "path"))).ToList();
            var diffLook = builders.Where(b => !reuse.Contains(Json.Str(b, "path"))).ToList();
            if (sameLook.Count > 0)
            {
                sb.Append("## UI built in code — style reference only\n\n");
                sb.Append("These scripts build UI at runtime. Read them to copy the exact colours, fonts, strokes, radii and asset ids, but do not call or extend them: new UI is built as Instances in StarterGui (Edit mode), and scripts only wire behaviour.\n\n");
                foreach (var b in sameLook)
                    sb.Append("- `").Append(Json.Str(b, "path")).Append("` (fonts: ").Append(string.Join(", ", (b["fonts"] as JsonArray ?? new JsonArray()).Select(x => x?.GetValue<string>() ?? ""))).Append(", ").Append(Json.Long(b, "uiRefs")).Append(" UI references)\n");
                sb.Append('\n');
            }
            if (diffLook.Count > 0)
            {
                sb.Append("## UI code in a different look — do not use for new UI unless asked\n\n");
                foreach (var b in diffLook)
                    sb.Append("- `").Append(Json.Str(b, "path")).Append("` (fonts: ").Append(string.Join(", ", (b["fonts"] as JsonArray ?? new JsonArray()).Select(x => x?.GetValue<string>() ?? ""))).Append(")\n");
                sb.Append('\n');
            }
        }
        sb.Append("## Rules\n\n");
        sb.Append("0. Never hardcode UI: build every ScreenGui/Frame/TextLabel as an Instance in StarterGui in Edit mode; scripts only find it and add behaviour, and repeated rows are clones of a template Instance.\n");
        sb.Append("1. Before building UI, read the reference components above (`inspect_instance`) and prefer `:Clone()`-ing an existing panel, header or button and changing its text/icon over creating new ones.\n");
        sb.Append("2. Reuse the same image asset ids for panels, buttons and icons where they fit.\n");
        sb.Append("3. Keep the same font family, outline colour/thickness, corner radius and gradient palette.\n");
        sb.Append("4. If the user asks for a different style, follow the user.\n");
        sb.Append("5. If it unclear whether the new UI should match (e.g. a debug or admin tool), ask the user.\n");
        return sb.ToString();
    }

    static void AppendItems(StringBuilder sb, string label, JsonNode? node)
    {
        var arr = node as JsonArray;
        if (arr == null || arr.Count == 0) return;
        var values = arr.OfType<JsonObject>().Select(x =>
        {
            var v = Json.Str(x, "value");
            var c = x["count"] == null ? 0 : (double)x["count"]!;
            return $"{v} (x{Math.Round(c, 1).ToString(System.Globalization.CultureInfo.InvariantCulture)})";
        });
        sb.Append("- ").Append(label).Append(": ").Append(string.Join(", ", values)).Append('\n');
    }

    static string JoinValues(JsonNode? node) =>
        string.Join(", ", (node as JsonArray ?? new JsonArray()).OfType<JsonObject>().Select(x => Json.Str(x, "value")));
}
