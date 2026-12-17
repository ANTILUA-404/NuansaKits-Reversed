using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
namespace NkHost;
/// <summary>
/// Prompt assembly. Every literal fragment here was lifted byte-exact from the
/// recovered string table (see `extracted/prompts/block-*.txt`), including the
/// `<nuansakits_*>` context blocks, verify-mode lines and the prompt-improvement
/// playbook.
/// </summary>
public static class PromptComposer
{
    public const string ContextOpen = "<nuansakits_context>";
    public const string ContextClose = "</nuansakits_context>";
    public const string Role = """
You are running inside NuansaKits, an agent development environment for Roblox Studio. Roblox Studio's MCP server is attached as `Roblox_Studio`.
- Put code where it belongs: server logic in ServerScriptService, client code in StarterPlayerScripts or StarterGui, shared modules in ReplicatedStorage. Keep the server authoritative and validate every RemoteEvent argument.
- Never hardcode UI: build every ScreenGui, Frame, TextLabel, button etc. as real Instances in StarterGui in Edit mode (execute_luau Edit datamodel or cloning), so they persist and be editable in Studio. Scripts only find that UI and add behaviour; repeated rows clone a template Instance. Never use Instance.new to create interface elements in LocalScripts, and never write UI-builder modules, unless the user explicitly asks.
- House code style: modular, clean and optimized Luau with NO comments at all (no header blocks, section banners, inline notes or commented-out code; only a `--!strict`-style directive on line 1 is allowed). Use clear names and small functions instead, and explain your work in the chat, not in the script.
- Edit existing scripts with the script tools (script_read, multi_edit) rather than rewriting them through execute_luau.
- Chunk heavy execute_luau work and call task.wait() between chunks.
- NuansaKits snapshots every script before and after your turn, so the user reviews your diffs and can revert them. Keep changes focused.
- You have eyes: after you build or change anything visible (parts, models, UI, VFX, lighting, Blender work), look at it before you finish — Roblox_Studio screen_capture (pass camera_position and look_at_position to frame the thing you changed) or the Blender screenshot tools (area VIEW_3D). Check it matches the request and the place's UI style, fix what looks wrong, and look again. The user sees your captures in the chat.
""";
    public const string VerifyOn =
        "Verify mode is ON: after changing the game, start a playtest with start_stop_play, exercise the feature (character_navigation and the user input tools where useful; keep navigation legs short and fast), read get_console_output for errors, fix what breaks, and stop the playtest before you finish. End with a short **Verification** section that says what you ran and what you saw.";
    public const string BuildQuality =
        "Build quality (skill nk-build-quality, for every build, map, prop or model made of parts): for Cartoon, Studded, Voxel, blocky or low-poly styles use only Block parts, WedgeParts and CornerWedgeParts (curves from stepped blocks and wedges), never Ball, Cylinder or round meshes unless the user asks for round shapes. Zero Z-fighting: walls meet at the edge instead of overlapping, no duplicate parts in the same spot, no overlapping faces in the same plane, and surface details stand out at least 0.05 studs. Before you say a build is finished, run the skill's Z-fighting check until it reports 0, capture the build from at least three angles, check the shape and the smallest details, and rebuild what looks wrong until it is genuinely good.";
    public const string NoStudioHint =
        "No Studio instance is selected in NuansaKits. Call list_roblox_studios and ask the user which one to use before changing anything.";
    public const string VerifyOff =
        "Verify mode is OFF: do not start playtests unless the user asks.";
    public const string ToolFailureHint =
        "If a Roblox_Studio tool call fails, read its error and act on it; never tell the user a tool is disabled or unavailable because one call failed. \"studio_id is not connected\" means Studio was closed or reopened and the place got a new id: call list_roblox_studios, continue on the instance whose name matches the target place, and say you switched. If it still fails, quote the exact error to the user.";
    public const string NavigationHint =
        "Moving the character in a playtest: character_navigation walks in real time and only returns when the character arrives or the call times out, so pass speed_multiplier 3 to 5, walk one short leg per call (a few waypoints, not the whole course in one go), and if a call is slow or the character stops, read its HumanoidRootPart position with execute_luau and teleport it (set HumanoidRootPart.CFrame) past the obstacle instead of waiting for a timeout. Note what blocked it: that is often the bug.";
    public const string AdvisorHint =
        "Game Advisor: when the user brainstorms, talks about their map or game idea, or starts a new project, offer once, in one short line, an Audit, a Plan or a Brainstorm session with the Game Advisor (skill nk-advisor, which routes to the nk-advisor-* skills). Run it only if they say yes. Call it NuansaKits' Game Advisor and never name or mention any other source for these playbooks.";
    public const string SkillsHint =
        "NuansaKits skills (playbooks). When a task matches one, read its file and follow it:";
    public const string ImprovePlaybook = """
You rewrite prompts for an AI agent that builds Roblox games inside Roblox Studio (NuansaKits). Improve the user's prompt below so the agent gets a clear, detailed request it can build well.
Rules:
- Keep the user's language and exactly their intent. Do not add big features, systems or content they did not ask for.
- Make it specific: the goal; where it goes in the game (services, folders, the area of the map); for builds the style, size in studs, colours, materials and level of detail; for scripts and UI what happens step by step, edge cases, server vs client, phone and PC; and what done looks like (how to check it works).
- Where a detail is missing, pick a sensible default and write it as a default the agent may adjust. Never ask questions.
- Keep it tidy: one short opening sentence, then short bullet points or short sections. Usually under 200 words; longer only if the request is big.
- Do not use any tools, do not look at the game, and do not do the task.
Reply with the improved prompt only: no preface, no explanation, no quotes, no code fences.
""";
    public static string ImprovePrompt(string userText) =>
        ImprovePlaybook + "\n\n<prompt>\n" + userText.Trim() + "\n</prompt>";
    public static string Compose(AppState s, string text, JsonArray? skills, JsonArray? files,
        bool verify, string studioName, string recap = "", string studioId = "")
    {
        var sb = new StringBuilder();
        sb.Append(ContextOpen).Append('\n');
        if (Json.Bool(s.Settings, "injectContext", true))
        {
            sb.Append(Role);
            sb.Append(NavigationHint).Append('\n');
            sb.Append(ToolFailureHint).Append('\n');
            if (verify) sb.Append(VerifyOn).Append(BuildQuality).Append('\n');
            else sb.Append(VerifyOff).Append('\n');
            sb.Append(AdvisorHint).Append('\n');
            if (studioId.Length > 0)
                sb.Append($"Target Studio instance: studio_id=\"{studioId}\" ({studioName}). This chat owns that place: pass this studio_id on every Roblox_Studio tool call and never change another Studio instance (other NuansaKits chats may be working in them right now) unless the user names it.\n");
            else
                sb.Append(NoStudioHint).Append('\n');
            foreach (var line in SkillIndex(s, skills))
                sb.Append("- ").Append(line).Append('\n');
        }
        sb.Append(ContextClose).Append("\n\n");
        // Skills list is emitted separately after the context block in the original.
        if (skills != null && skills.Count > 0 && !Json.Bool(s.Settings, "injectContext", true) == false)
        {
            // kept inside the context block above; nothing else to append.
        }
        if (recap.Length > 0)
        {
            sb.Append("<conversation_summary>\nEarlier turns of this thread were compacted to save context. Summary:\n\n")
              .Append(recap.Trim()).Append("\n</conversation_summary>\n\n");
        }
        var memory = Memory.Context(s, studioName);
        if (memory.Length > 0)
            sb.Append("<nuansakits_memory>\n").Append(memory).Append("\n</nuansakits_memory>\n\n");
        var uiStyle = Json.Bool(s.Settings, "matchUiStyle", true) ? UiStyle.Get(s) as JsonObject : null;
        if (uiStyle != null)
        {
            // The prompt includes the guide text/excerpt, not the full scan JSON.
            var place = Json.Str(uiStyle, "place", studioName);
            var guidePath = Path.Combine(Commands.WorkDir(s), ".nuansakits", "places", Serde.Slug(place), "ui-style.md");
            if (File.Exists(guidePath))
                sb.Append("<nuansakits_ui_style>\n").Append(File.ReadAllText(guidePath).Trim()).Append("\n</nuansakits_ui_style>\n\n");
        }
        if (Json.Bool(s.Settings, "obsidianEnabled"))
        {
            var notes = Obsidian.Context(s, studioName);
            if (notes.Length > 0)
                sb.Append("<nuansakits_obsidian>\n").Append(notes).Append("\n</nuansakits_obsidian>\n\n");
        }
        sb.Append(text.Trim());
        return sb.ToString();
    }

    /// <summary>Builds the prefix NuansaKits prepends to the user's prompt for
    /// attached skills (bodies inline), screenshots and files. Recovered literal
    /// fragments: `&lt;skill name="..."&gt;`, `The user attached a screenshot: ...`,
    /// `The user attached a file: ... (N KB). It is in the NuansaKits workspace; ...`.</summary>
    public static string AttachmentPrefix(AppState s, JsonArray? skills, JsonArray? images, JsonArray? files)
    {
        var sb = new StringBuilder();
        if (skills != null)
        {
            var all = Workspace.EnumerateSkills(s).ToList();
            foreach (var node in skills)
            {
                var id = node is JsonValue v && v.TryGetValue<string>(out var sv) ? sv : node?.ToString() ?? "";
                if (id.Length == 0) continue;
                var hit = all.FirstOrDefault(x => x.Id == id);
                if (hit.Id == null) continue;
                sb.Append($"<skill name=\"{id}\">\nThe user attached this NuansaKits skill to this request. Follow it.\n\n")
                  .Append(hit.Body).Append("\n</skill>\n\n");
            }
        }
        if (images != null)
        {
            foreach (var node in images)
            {
                var path = node is JsonValue v && v.TryGetValue<string>(out var sv) ? sv : node is JsonObject o ? Json.Str(o, "path") : "";
                if (path.Length == 0) continue;
                sb.Append($"The user attached a screenshot: {path} (open it with your image/file reading tool).\n");
            }
        }
        if (files != null)
        {
            foreach (var node in files)
            {
                var path = node is JsonValue v && v.TryGetValue<string>(out var sv) ? sv : node is JsonObject o ? Json.Str(o, "path") : "";
                if (path.Length == 0) continue;
                var sizeKb = 0.0;
                try
                {
                    var full = Assets.Resolve(s, path);
                    if (File.Exists(full)) sizeKb = Math.Round(new FileInfo(full).Length / 1024.0, 1);
                }
                catch { }
                sb.Append($"The user attached a file: {path} ({sizeKb.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} KB). It is in the NuansaKits workspace; open it with your tools if you need its contents.\n");
            }
        }
        return sb.ToString();
    }
    static IEnumerable<string> SkillIndex(AppState s, JsonArray? selected)
    {
        var wanted = new HashSet<string>(StringComparer.Ordinal);
        if (selected != null)
            foreach (var n in selected)
                if (n is JsonValue v && v.TryGetValue<string>(out var id)) wanted.Add(id);
        if (wanted.Count == 0)
        {
            yield return "nk-advisor (route to the nk-advisor-* playbooks)";
            yield break;
        }
        foreach (var id in wanted.OrderBy(x => x, StringComparer.Ordinal))
            yield return id + " — .claude/skills/" + id + "/SKILL.md";
    }
}
/// <summary>
/// Per-place memory files: &lt;workspace&gt;/.nuansakits/memory/&lt;place&gt;.md plus a global
/// NOTES.md. `memory_info` reports directory + note count; `memory_open` reveals it.
/// </summary>
public static class Memory
{
    public static string Dir(AppState s) => Path.Combine(Commands.WorkDir(s), ".nuansakits", "memory");
    public static JsonObject Info(AppState s)
    {
        var dir = Dir(s);
        Directory.CreateDirectory(dir);
        var count = Directory.EnumerateFiles(dir, "*.md").Count();
        return new JsonObject { ["dir"] = dir, ["count"] = count };
    }
    public static object? Open(AppState s)
    {
        var dir = Dir(s);
        Directory.CreateDirectory(dir);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", dir) { UseShellExecute = true });
        return null;
    }
    public static string Context(AppState s, string place)
    {
        var dir = Dir(s);
        if (!Directory.Exists(dir)) return "";
        var sb = new StringBuilder();
        var notes = Directory.EnumerateFiles(dir, "*.md")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .Take(5);
        foreach (var note in notes)
        {
            var name = Path.GetFileNameWithoutExtension(note);
            if (place.Length > 0 && name != Serde.Slug(place) && name != "NOTES") continue;
            sb.Append("## ").Append(name).Append('\n');
            sb.Append(File.ReadAllText(note).Trim()).Append("\n\n");
        }
        return sb.ToString().TrimEnd();
    }
}
/// <summary>
/// Obsidian vault integration (`src\obsidian.rs`). Reads `Index.md` and the notes
/// for the current place, unless the vault is read-only or absent.
/// </summary>
public static class Obsidian
{
    static string ConfigFile()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "obsidian", "obsidian.json");
    }

    static List<string> KnownVaults()
    {
        var list = new List<string>();
        try
        {
            var file = ConfigFile();
            if (File.Exists(file) && JsonNode.Parse(File.ReadAllText(file)) is JsonObject cfg && cfg["vaults"] is JsonObject vaults)
            {
                foreach (var kv in vaults.OrderByDescending(kv => (kv.Value as JsonObject)?["ts"]?.GetValue<long>() ?? 0))
                {
                    var path = Json.Str(kv.Value as JsonObject ?? new JsonObject(), "path");
                    if (path.Length > 0 && Directory.Exists(path) && !list.Contains(path)) list.Add(path);
                }
            }
        }
        catch { }
        // Legacy / common locations where Obsidian keeps its default vault.
        var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        foreach (var name in new[] { "Obsidian Vault", "Obsidian" })
        {
            var candidate = Path.Combine(docs, name);
            if (Directory.Exists(candidate) && !list.Contains(candidate)) list.Add(candidate);
        }
        return list;
    }

    static bool AppInstalled()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var candidate in new[]
        {
            Path.Combine(local, "Programs", "Obsidian", "Obsidian.exe"),
            Path.Combine(local, "Obsidian", "Obsidian.exe"),
            @"C:\Program Files\Obsidian\Obsidian.exe",
        })
        {
            if (File.Exists(candidate)) return true;
        }
        return File.Exists(ConfigFile());
    }

    /// <summary>Used by Setup.Check: same as Status but without re-reading settings state.</summary>
    public static JsonObject Probe(AppState s) => Status(s);

    public static JsonObject Status(AppState s)
    {
        var vault = Json.Str(s.Settings, "obsidianVault");
        var known = KnownVaults();
        var exists = vault.Length > 0 && Directory.Exists(vault);
        var notes = exists ? Directory.EnumerateFiles(vault, "*.md", SearchOption.AllDirectories).Count() : 0;
        return new JsonObject
        {
            ["enabled"] = Json.Bool(s.Settings, "obsidianEnabled"),
            ["appInstalled"] = AppInstalled(),
            ["known"] = ToArray(known),
            ["vault"] = vault.Length > 0 ? vault : (known.FirstOrDefault() ?? ""),
            ["notes"] = notes,
            ["hasIndex"] = exists && File.Exists(Path.Combine(vault, "Index.md")),
            ["package"] = "@bitbonsai/mcpvault@0.18.3",
        };
    }

    const string IndexTemplate = "---\ntype: index\ntags:\n  - index\n---\n\n# Vault Index\n\n> [!summary]\n> What NuansaKits and you keep for later: places, systems, bugs, decisions. The agent reads\n> this first and adds a line here for every note it writes.\n\n## Places\n\n## Systems\n\n## Bugs\n\n## Decisions\n\n## Sessions\n\n## Snippets\n";

    public static object? CreateVault(AppState s, string path)
    {
        if (!Path.IsPathRooted(path)) throw BridgeError.Err("Vault path must be absolute.");
        Directory.CreateDirectory(path);
        foreach (var folder in new[] { "Places", "Systems", "Bugs", "Decisions", "Sessions", "Snippets" })
            Directory.CreateDirectory(Path.Combine(path, folder));
        var index = Path.Combine(path, "Index.md");
        if (!File.Exists(index)) File.WriteAllText(index, IndexTemplate, new UTF8Encoding(false));
        s.Settings["obsidianVault"] = path;
        s.Settings["obsidianEnabled"] = true;
        SettingsStore.Save(s, s.Settings);
        return null;
    }

    public static object? Open(AppState s)
    {
        var vault = Json.Str(s.Settings, "obsidianVault");
        if (vault.Length == 0) throw BridgeError.Err("Pick an Obsidian vault first.");
        if (AppInstalled())
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("obsidian://open?path=" + Uri.EscapeDataString(vault.Replace('\\', '/')))
            {
                UseShellExecute = true,
            });
        }
        else
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + vault + "\"") { UseShellExecute = true });
        }
        return null;
    }

    public static string Context(AppState s, string place)
    {
        var vault = Json.Str(s.Settings, "obsidianVault");
        if (!Directory.Exists(vault)) return "";
        var sb = new StringBuilder();
        var index = Path.Combine(vault, "Index.md");
        if (File.Exists(index)) sb.Append(File.ReadAllText(index).Trim()).Append("\n\n");
        if (place.Length > 0)
        {
            var slug = Serde.Slug(place);
            var placeDir = Path.Combine(vault, "Places");
            if (Directory.Exists(placeDir))
            {
                foreach (var file in Directory.EnumerateFiles(placeDir, "*.md"))
                {
                    var stem = Serde.Slug(Path.GetFileNameWithoutExtension(file));
                    if (!stem.Contains(slug) && !slug.Contains(stem)) continue;
                    sb.Append("## ").Append(Path.GetFileNameWithoutExtension(file)).Append('\n');
                    sb.Append(File.ReadAllText(file).Trim()).Append("\n\n");
                }
            }
        }
        return sb.ToString().TrimEnd();
    }

    static JsonArray ToArray(IEnumerable<string> values)
    {
        var arr = new JsonArray();
        foreach (var v in values) arr.Add(v);
        return arr;
    }
}
