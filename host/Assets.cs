using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
namespace NkHost;
/// <summary>
/// Workspace asset browser. Every path is relative to `settings.workspaceDir`
/// and sanitised so a command can never escape it (`src\assets.rs` behaves the
/// same way: `assets_list` returns `path`, `rel`, `name`, `kind`, `bytes`,
/// `modified`).
/// </summary>
public static class Assets
{
    static readonly HashSet<string> Vector = new(StringComparer.OrdinalIgnoreCase) { ".svg" };
    static readonly HashSet<string> Model = new(StringComparer.OrdinalIgnoreCase) { ".glb", ".gltf", ".fbx", ".obj", ".blend", ".usdz", ".stl" };
    static readonly HashSet<string> Animation = new(StringComparer.OrdinalIgnoreCase) { ".rbxanim.json", ".rbxanim", ".bvh" };
    static readonly HashSet<string> Texture = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".webp", ".tga", ".exr", ".hdr" };
    static readonly HashSet<string> Image = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif" };
    public static string Root(AppState s) => Commands.WorkDir(s);
    public static string Resolve(AppState s, string rel)
    {
        var root = Path.GetFullPath(Root(s));
        var cleaned = rel.Replace('/', Path.DirectorySeparatorChar);
        var full = Path.IsPathRooted(cleaned)
            ? Path.GetFullPath(cleaned)
            : Path.GetFullPath(Path.Combine(root, cleaned));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw BridgeError.Err("Path escapes the workspace");
        return full;
    }
    static string Kind(string name)
    {
        if (name.EndsWith(".rbxanim.json", StringComparison.OrdinalIgnoreCase)) return "animation";
        var ext = Path.GetExtension(name);
        if (Vector.Contains(ext)) return "vector";
        if (Model.Contains(ext)) return "model";
        if (Animation.Contains(ext)) return "animation";
        if (Texture.Contains(ext)) return "texture";
        if (ext.Equals(".json", StringComparison.OrdinalIgnoreCase)) return "data";
        if (ext.Equals(".luau", StringComparison.OrdinalIgnoreCase) || ext.Equals(".lua", StringComparison.OrdinalIgnoreCase)) return "script";
        if (ext.Equals(".md", StringComparison.OrdinalIgnoreCase)) return "doc";
        return "file";
    }
    public static JsonArray List(AppState s)
    {
        var arr = new JsonArray();
        var root = Root(s);
        if (!Directory.Exists(root)) return arr;
        var skip = new[] { ".claude", ".nuansakits", ".git", "node_modules" };
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (skip.Any(k => rel.StartsWith(k + "/", StringComparison.Ordinal))) continue;
            var info = new FileInfo(file);
            arr.Add(new JsonObject
            {
                ["path"] = rel,
                ["rel"] = rel,
                ["name"] = info.Name,
                ["kind"] = Kind(info.Name),
                ["bytes"] = info.Length,
                ["modified"] = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds(),
            });
        }
        return arr;
    }
    public static string Text(AppState s, string rel)
    {
        var path = Resolve(s, rel);
        if (!File.Exists(path)) throw BridgeError.Err($"asset_text: {rel} not found");
        return File.ReadAllText(path);
    }
    public static string Base64(AppState s, string rel)
    {
        var path = Resolve(s, rel);
        if (!File.Exists(path)) throw BridgeError.Err($"asset_base64: {rel} not found");
        return Convert.ToBase64String(File.ReadAllBytes(path));
    }
    public static string DataUrl(AppState s, string rel)
    {
        var path = Resolve(s, rel);
        if (!File.Exists(path)) throw BridgeError.Err($"asset_data_url: {rel} not found");
        var mime = Mime(path);
        return $"data:{mime};base64,{Convert.ToBase64String(File.ReadAllBytes(path))}";
    }
    public static string Mime(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            ".bmp" => "image/bmp",
            ".svg" => "image/svg+xml",
            ".json" => "application/json",
            ".glb" => "model/gltf-binary",
            ".gltf" => "model/gltf+json",
            ".fbx" => "application/octet-stream",
            ".md" => "text/markdown",
            ".luau" or ".lua" => "text/plain",
            ".txt" => "text/plain",
            _ => "application/octet-stream",
        };
    }
    /// <summary>Rasterises an SVG/PNG into `exports/&lt;name&gt;_&lt;size&gt;.png`, the same
    /// relative path the recovered bundle expects back from `asset_render`.</summary>
    public static string Render(AppState s, string rel, long size)
    {
        var src = Resolve(s, rel);
        if (!File.Exists(src)) throw BridgeError.Err($"asset_render: {rel} not found");
        var nameNoExt = Path.GetFileNameWithoutExtension(rel).Replace(".svg", "");
        var dir = rel.StartsWith("icons/", StringComparison.Ordinal) ? rel[6..] : rel;
        dir = Path.GetDirectoryName(dir)?.Replace('\\', '/') ?? "";
        var outRel = $"exports/{(dir.Length > 0 ? dir + "/" : "")}{nameNoExt}_{size}.png";
        var outPath = Resolve(s, outRel);
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        using var bmp = new Bitmap((int)size, (int)size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.Clear(Color.Transparent);
            if (src.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            {
                var svg = File.ReadAllText(src);
                g.FillRectangle(new SolidBrush(Color.FromArgb(22, 24, 27)), 0, 0, size, size);
                SvgPreview.Draw(g, svg, new RectangleF(0, 0, size, size));
            }
            else
            {
                using var img = System.Drawing.Image.FromFile(src);
                g.DrawImage(img, new Rectangle(0, 0, (int)size, (int)size));
            }
        }
        bmp.Save(outPath, ImageFormat.Png);
        return outRel;
    }
    public static JsonArray Textures(AppState s, string rel)
    {
        var arr = new JsonArray();
        var full = Resolve(s, rel);
        var dir = Directory.Exists(full) ? full : Path.GetDirectoryName(full) ?? Root(s);
        if (!Directory.Exists(dir) || rel.Length == 0) return arr;
        var stem = Path.GetFileNameWithoutExtension(rel);
        foreach (var file in Directory.EnumerateFiles(dir))
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            if (!Texture.Contains(ext)) continue;
            var baseName = Path.GetFileNameWithoutExtension(file);
            if (stem.Length > 0 && !baseName.StartsWith(stem, StringComparison.OrdinalIgnoreCase)) continue;
            // The preview loader does `for (const [name, dataUrl] of await assetTextures(path))`
            var info = new FileInfo(file);
            arr.Add(new JsonArray
            {
                info.Name,
                $"data:{Mime(file)};base64,{Convert.ToBase64String(File.ReadAllBytes(file))}",
            });
        }
        return arr;
    }
    public static object? Upload(AppState s, JsonObject a) => RobloxUpload.Upload(s, a);
    public static JsonArray Download(AppState s, string input)
    {
        var ids = RobloxAssetApi.ParseAssetIds(input);
        if (ids.Count == 0) throw BridgeError.Err("No asset ids found. Paste ids, rbxassetid:// links or roblox.com URLs.");
        if (ids.Count > 25) throw BridgeError.Err("Download up to 25 assets at a time.");
        var api = RobloxAssetApi.For(s);
        var results = new JsonArray();
        var dir = Path.Combine(Root(s), "downloads");
        foreach (var id in ids)
        {
            try
            {
                var (bytes, typeName, fileName) = api.DownloadWithDetails(id);
                Directory.CreateDirectory(dir);
                var safeName = string.IsNullOrWhiteSpace(fileName) ? $"asset-{id}.bin" : Path.GetFileName(fileName);
                if (safeName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) safeName = $"asset-{id}.bin";
                var path = Path.Combine(dir, safeName);
                var n = 1;
                while (File.Exists(path))
                {
                    var stem = Path.GetFileNameWithoutExtension(safeName);
                    var ext = Path.GetExtension(safeName);
                    path = Path.Combine(dir, $"{stem}-{n++}{ext}");
                }
                File.WriteAllBytes(path, bytes);
                results.Add(new JsonObject
                {
                    ["id"] = id,
                    ["ok"] = true,
                    ["type"] = typeName,
                    ["name"] = safeName,
                    ["path"] = Path.GetRelativePath(Root(s), path).Replace('\\', '/'),
                    ["bytes"] = bytes.Length,
                });
            }
            catch (Exception ex)
            {
                results.Add(new JsonObject { ["id"] = id, ["ok"] = false, ["error"] = ex.Message });
            }
        }
        return results;
    }
    public static string BlendPreview(AppState s, string rel)
    {
        var path = Resolve(s, rel);
        if (!File.Exists(path)) throw BridgeError.Err($"blend_preview: {rel} not found");
        // A .blend needs Blender; the app exports a GLB next to it via
        // `tools/blend/export_glb.py`, and previews that. Mirror that contract.
        var candidate = Path.ChangeExtension(path, ".glb");
        if (!File.Exists(candidate))
        {
            var sibling = Path.Combine(Path.GetDirectoryName(path)!, "exports",
                Path.GetFileNameWithoutExtension(path) + ".glb");
            if (File.Exists(sibling)) candidate = sibling;
            else throw BridgeError.Err("No GLB preview yet. Run the Blender export first.");
        }
        return Convert.ToBase64String(File.ReadAllBytes(candidate));
    }
}
