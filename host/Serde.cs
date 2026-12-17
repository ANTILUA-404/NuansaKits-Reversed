using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NkHost;

/// <summary>
/// Rust `serde` compatibility layer. The recovered bundle talks to the Rust
/// backend in these shapes; keeping the same field names and defaults is what
/// makes the clone drop-in compatible.
/// </summary>
public static class Serde
{
    public static JsonObject Skill(string id, string name, string description, string category,
        string icon, string body, bool builtin, JsonArray? extraSources = null)
    {
        var o = new JsonObject
        {
            ["id"] = id,
            ["name"] = name,
            ["description"] = description,
            ["category"] = category,
            ["icon"] = icon,
            ["body"] = body,
            ["builtin"] = builtin,
            ["modified"] = false,
            ["enabled"] = true,
        };
        return o;
    }

    /// <summary>Parses `name:` / `description:` from SKILL.md YAML frontmatter.</summary>
    public static (string Name, string Description, string Category, string Icon) Frontmatter(
        string body, string fallbackName)
    {
        var name = fallbackName;
        var desc = "";
        var category = "Custom";
        var icon = "book";
        if (body.StartsWith("---"))
        {
            var end = body.IndexOf("\n---", 3);
            if (end > 0)
            {
                foreach (var raw in body.Substring(3, end - 3).Split('\n'))
                {
                    var line = raw.TrimEnd('\r');
                    var idx = line.IndexOf(':');
                    if (idx <= 0) continue;
                    var key = line[..idx].Trim();
                    var val = line[(idx + 1)..].Trim().Trim('"').Trim('\'');
                    switch (key)
                    {
                        case "name": if (val.Length > 0) name = val; break;
                        case "description": desc = val; break;
                        case "category": category = val; break;
                        case "icon": icon = val; break;
                    }
                }
            }
        }
        return (name, desc, category, icon);
    }

    public static string Slug(string name)
    {
        var sb = new StringBuilder();
        foreach (var ch in name.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch) && ch < 128) sb.Append(ch);
            else if (ch == ' ' || ch == '_' || ch == '-') sb.Append('-');
        }
        var s = sb.ToString();
        while (s.Contains("--")) s = s.Replace("--", "-");
        return s.Trim('-');
    }

    /// <summary>Placeholder keys the bundle uses for images it does not send
    /// (`__TAURI_TO_IPC_KEY__`); mirrors tauri's IPC key filtering on the Rust side.</summary>
    public static bool IsIpcKey(string key) => key.StartsWith("__") && key.EndsWith("__");
}
