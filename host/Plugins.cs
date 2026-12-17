using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
namespace NkHost;
/// <summary>
/// Built-in Tauri plugin commands. Event listeners are kept in the JS shim, so
/// `plugin:event|listen` registers there and never reaches this class in normal
/// operation; the handlers remain for direct/invoked compatibility. Window
/// commands mirror the `@tauri-apps/api/window` surface the recovered bundle
/// imports (74 commands), including the 43 getters/setters the app itself never
/// calls. Images are real RGBA buffers decoded from paths or bytes.
/// </summary>
public static class Plugins
{
    static int nextEventId = 1;
    static int nextRid = 1;
    static readonly Dictionary<int, (string Event, int CallbackId)> Listeners = new();
    static readonly Dictionary<int, ImageResource> Images = new();
    static readonly Dictionary<string, MainForm> ExtraWindows = new(StringComparer.Ordinal);
    static readonly object Gate = new();
    sealed class ImageResource
    {
        public int Width;
        public int Height;
        public byte[] Rgba = Array.Empty<byte>();
    }
    public static object Listen(AppState s, BridgeCtx ctx, JsonObject a)
    {
        var evt = Json.Str(a, "event");
        var handler = Json.Long(a, "handler");
        lock (Gate)
        {
            var id = nextEventId++;
            Listeners[id] = (evt, (int)handler);
            return id;
        }
    }
    public static object? Unlisten(AppState s, JsonObject a)
    {
        var id = (int)Json.Long(a, "eventId");
        lock (Gate) Listeners.Remove(id);
        return null;
    }
    public static object? Emit(AppState s, BridgeCtx ctx, JsonObject a)
    {
        var evt = Json.Str(a, "event");
        var payload = a.TryGetPropertyValue("payload", out var p) ? p?.DeepClone() : null;
        ctx.PostJsonToWeb(new JsonObject
        {
            ["type"] = "tauri://event",
            ["event"] = evt,
            ["id"] = -1,
            ["payload"] = payload,
        });
        return null;
    }
    // ---- window -------------------------------------------------------------
    public static object? Window(Action<MainForm> action)
    {
        var form = WindowHost.Form ?? throw BridgeError.Err("No window");
        if (form.InvokeRequired) form.Invoke(() => action(form));
        else action(form);
        return null;
    }
    public static object? Window(Func<MainForm, object?> fn)
    {
        var form = WindowHost.Form ?? throw BridgeError.Err("No window");
        if (form.InvokeRequired) return form.Invoke(() => fn(form));
        return fn(form);
    }
    static MainForm Form => WindowHost.Form ?? throw BridgeError.Err("No window");
    public static object IsMaximized() => Window(f => f.WindowState == System.Windows.Forms.FormWindowState.Maximized)!;
    public static object IsMinimized() => Window(f => f.WindowState == System.Windows.Forms.FormWindowState.Minimized)!;
    public static object IsFocused() => Window(f => f.ContainsFocus)!;
    public static object IsFullscreen() => Window(f => f.Fullscreen)!;
    public static object IsDecorated() => Window(f => f.Decorated)!;
    public static object IsResizable() => Window(f => f.Resizable)!;
    public static object IsEnabled() => Window(f => f.Enabled)!;
    public static object IsVisible() => Window(f => f.Visible)!;
    public static object IsAlwaysOnTop() => Window(f => f.TopMost)!;
    public static object IsMaximizable() => true;
    public static object IsMinimizable() => true;
    public static object IsClosable() => true;
    public static object InnerSize() => Window(f => new JsonObject
    {
        ["width"] = f.ClientSize.Width,
        ["height"] = f.ClientSize.Height,
    })!;
    public static object OuterSize() => Window(f => new JsonObject
    {
        ["width"] = f.Width,
        ["height"] = f.Height,
    })!;
    public static object InnerPosition() => Window(f =>
    {
        var p = f.PointToScreen(Point.Empty);
        return new JsonObject { ["x"] = p.X, ["y"] = p.Y };
    })!;
    public static object OuterPosition() => Window(f => new JsonObject { ["x"] = f.Left, ["y"] = f.Top })!;
    public static object ScaleFactor() => Window(f => f.DeviceDpi / 96.0)!;
    public static object? SetSize(JsonObject a)
    {
        if (TryReadSize(a.TryGetPropertyValue("value", out var v) ? v : null, out var w, out var h))
            Window(f => f.ClientSize = new Size(w, h));
        return null;
    }
    public static object? SetMinSize(JsonObject a)
    {
        if (TryReadSize(a.TryGetPropertyValue("value", out var v) ? v : null, out var w, out var h))
            Window(f => f.MinimumSize = new Size(w, h));
        return null;
    }
    public static object? SetMaxSize(JsonObject a)
    {
        if (TryReadSize(a.TryGetPropertyValue("value", out var v) ? v : null, out var w, out var h))
            Window(f => f.MaximumSize = new Size(w, h));
        else
            Window(f => f.MaximumSize = Size.Empty);
        return null;
    }
    public static object? SetSizeConstraints(JsonObject a)
    {
        var value = a["value"] as JsonObject;
        if (value == null) return null;
        Window(f =>
        {
            var minW = ReadDim(value["minWidth"]);
            var minH = ReadDim(value["minHeight"]);
            var maxW = ReadDim(value["maxWidth"]);
            var maxH = ReadDim(value["maxHeight"]);
            if (minW > 0 && minH > 0) f.MinimumSize = new Size((int)minW, (int)minH);
            if (maxW > 0 && maxH > 0) f.MaximumSize = new Size((int)maxW, (int)maxH);
        });
        return null;
    }
    static double ReadDim(JsonNode? node)
    {
        if (node is not JsonObject obj) return 0;
        var inner = obj["Logical"] as JsonObject ?? obj["Physical"] as JsonObject ?? obj;
        if (inner.TryGetPropertyValue("width", out var w) && w != null)
            return Convert.ToDouble(w.ToString(), System.Globalization.CultureInfo.InvariantCulture);
        if (inner.TryGetPropertyValue("height", out var h) && h != null)
            return Convert.ToDouble(h.ToString(), System.Globalization.CultureInfo.InvariantCulture);
        return 0;
    }
    public static object? SetPosition(JsonObject a)
    {
        if (TryReadPosition(a.TryGetPropertyValue("value", out var v) ? v : null, out var x, out var y))
            Window(f => f.Location = new Point(x, y));
        return null;
    }
    public static object? SetResizable(JsonObject a)
    {
        var on = Json.Bool(a, "value", true);
        Window(f => f.Resizable = on);
        return null;
    }
    public static object? SetDecorations(JsonObject a)
    {
        var on = Json.Bool(a, "value", true);
        Window(f => f.SetDecorated(on));
        return null;
    }
    public static object? SetFullscreen(JsonObject a)
    {
        var on = Json.Bool(a, "value", false);
        Window(f => f.SetFullscreen(on));
        return null;
    }
    public static object? WindowCall(string name, JsonObject a)
    {
        switch (name)
        {
            case "create":
            {
                var options = a["options"] as JsonObject ?? new JsonObject();
                var label = Json.Str(options, "label", "window" + (ExtraWindows.Count + 1));
                CreateWindow(label, Json.Str(options, "title", "NuansaKits"), options);
                return null;
            }
            case "minimize": return Window(w => w.DoMinimize());
            case "unminimize": return Window(w => { if (w.WindowState == System.Windows.Forms.FormWindowState.Minimized) w.WindowState = System.Windows.Forms.FormWindowState.Normal; });
            case "maximize": return Window(w => w.WindowState = System.Windows.Forms.FormWindowState.Maximized);
            case "unmaximize": return Window(w => w.WindowState = System.Windows.Forms.FormWindowState.Normal);
            case "toggle_maximize": return Window(w => w.DoToggleMaximize());
            case "internal_toggle_maximize": return Window(w => w.DoToggleMaximize());
            case "is_maximized": return IsMaximized();
            case "is_minimized": return IsMinimized();
            case "is_focused": return IsFocused();
            case "is_fullscreen": return IsFullscreen();
            case "is_decorated": return IsDecorated();
            case "is_resizable": return IsResizable();
            case "is_enabled": return IsEnabled();
            case "is_visible": return IsVisible();
            case "is_always_on_top": return IsAlwaysOnTop();
            case "is_maximizable": return IsMaximizable();
            case "is_minimizable": return IsMinimizable();
            case "is_closable": return IsClosable();
            case "close": return Window(w => w.Close());
            case "destroy": return Window(w => w.DoDestroy());
            case "hide": return Window(w => w.Hide());
            case "show": return Window(w => w.Show());
            case "set_focus": return Window(w => { w.Activate(); w.BringToFront(); });
            case "center": return Window(w => w.CenterWindow());
            case "start_dragging": return Window(w => w.DoStartDrag());
            case "start_resize_dragging": return Window(w => w.DoStartResize(Json.Str(a, "value")));
            case "set_enabled": return Window(w => w.Enabled = Json.Bool(a, "value", true));
            case "set_resizable": return SetResizable(a);
            case "set_decorations": return SetDecorations(a);
            case "set_shadow": return Window(w => w.Shadow = Json.Bool(a, "value", true));
            case "set_always_on_top": return Window(w => w.TopMost = Json.Bool(a, "value", false));
            case "set_always_on_bottom": return Window(w => w.AlwaysOnBottom = Json.Bool(a, "value", false));
            case "set_fullscreen": return SetFullscreen(a);
            case "set_fullscreen_on_monitor": return SetFullscreen(a);
            case "set_simple_fullscreen": return SetFullscreen(a);
            case "set_maximizable":
            case "set_minimizable":
            case "set_closable":
            case "set_focusable":
            case "set_content_protected":
            case "set_ignore_cursor_events":
            case "set_visible_on_all_workspaces":
            case "set_skip_taskbar":
            case "set_cursor_grab":
            case "set_cursor_visible":
            case "set_cursor_icon":
            case "set_cursor_position":
            case "set_effects":
            case "set_title_bar_style":
                // Accepted and tracked where WinForms has a matching concept; no
                // native API exists for the remaining platform hints.
                Window(w => w.NoteWindowOption(name, a.TryGetPropertyValue("value", out var val) ? val?.DeepClone() : null));
                return null;
            case "set_theme":
            {
                var value = Json.Str(a, "value", "dark");
                Window(w => w.SetTheme(value));
                return null;
            }
            case "set_background_color":
                Window(w => w.SetBackgroundColor(a.TryGetPropertyValue("value", out var bc) ? bc : null));
                return null;
            case "set_title":
                Window(w => w.Text = Json.Str(a, "value"));
                return null;
            case "set_size": return SetSize(a);
            case "set_position": return SetPosition(a);
            case "set_min_size": return SetMinSize(a);
            case "set_max_size": return SetMaxSize(a);
            case "set_size_constraints": return SetSizeConstraints(a);
            case "set_icon":
            case "set_overlay_icon":
                return null;
            case "set_badge_count":
            case "set_badge_label":
            case "set_progress_bar":
                Window(w => w.NoteWindowOption(name, a.TryGetPropertyValue("value", out var bv) ? bv?.DeepClone() : null));
                return null;
            case "request_user_attention":
                Window(w => w.FlashAttention());
                return null;
            case "inner_size": return InnerSize();
            case "outer_size": return OuterSize();
            case "inner_position": return InnerPosition();
            case "outer_position": return OuterPosition();
            case "scale_factor": return ScaleFactor();
            case "theme": return Window(w => w.AppTheme)!;
            case "title": return Window(w => w.Text)!;
            case "activity_name":
            case "scene_identifier":
                return null;
            case "get_all_windows": return AllWindows();
            default:
                throw BridgeError.Err("plugin:window|" + name + " is not implemented");
        }
    }
    static bool TryReadSize(JsonNode? node, out int width, out int height)
    {
        width = 0; height = 0;
        if (node is not JsonObject obj) return false;
        var inner = obj["Logical"] as JsonObject ?? obj["Physical"] as JsonObject ?? obj;
        width = (int)Json.Long(inner, "width");
        height = (int)Json.Long(inner, "height");
        return width > 0 && height > 0;
    }
    static bool TryReadPosition(JsonNode? node, out int x, out int y)
    {
        x = 0; y = 0;
        if (node is not JsonObject obj) return false;
        var inner = obj["Logical"] as JsonObject ?? obj["Physical"] as JsonObject ?? obj;
        if (!inner.ContainsKey("x") && !inner.ContainsKey("y")) return false;
        x = (int)Json.Long(inner, "x");
        y = (int)Json.Long(inner, "y");
        return true;
    }
    static void CreateWindow(string label, string title, JsonObject options)
    {
        if (ExtraWindows.ContainsKey(label)) throw BridgeError.Err($"window label already exists: {label}");
        var form = WindowHost.Form;
        var w = new System.Windows.Forms.Form
        {
            Text = title,
            Width = (int)Json.Long(options, "width", 800),
            Height = (int)Json.Long(options, "height", 600),
            StartPosition = System.Windows.Forms.FormStartPosition.CenterParent,
            BackColor = Color.FromArgb(0x0e, 0x0f, 0x11),
        };
        if (Json.Bool(options, "decorations", true) == false) w.FormBorderStyle = System.Windows.Forms.FormBorderStyle.None;
        ExtraWindows[label] = null!;
        w.FormClosed += (_, _) => ExtraWindows.Remove(label);
        w.Load += (_, _) =>
        {
            if (form != null)
                try { form.PublishEvent("tauri://window-created", label); } catch { }
        };
        w.Show(form);
    }
    public static JsonArray AllWindows()
    {
        var arr = new JsonArray { "main" };
        foreach (var label in ExtraWindows.Keys) arr.Add(label);
        return arr;
    }
    // ---- dialog / opener ----------------------------------------------------
    public static object? DialogOpen(JsonObject a)
    {
        var options = Json.Obj(a, "options");
        var filter = "";
        var multi = false;
        var directory = false;
        var title = "";
        if (options != null)
        {
            multi = Json.Bool(options, "multiple");
            directory = Json.Bool(options, "directory");
            title = Json.Str(options, "title");
            if (options["filters"] is JsonArray filters && filters.Count > 0 && filters[0] is JsonObject f)
            {
                var name = Json.Str(f, "name", "Files");
                var exts = string.Join(";", (f["extensions"] as JsonArray ?? new JsonArray())
                    .Select(x => x?.GetValue<string>() ?? "")
                    .Where(x => x.Length > 0)
                    .Select(x => x == "*" ? "*" : "*." + x.TrimStart('*', '.')));
                filter = $"{name}|{exts}";
            }
        }
        object? Result()
        {
            if (directory)
            {
                using var folder = new System.Windows.Forms.FolderBrowserDialog();
                if (title.Length > 0) folder.Description = title;
                return folder.ShowDialog() == System.Windows.Forms.DialogResult.OK ? folder.SelectedPath : null;
            }
            using var dlg = new System.Windows.Forms.OpenFileDialog
            {
                Filter = filter.Length > 0 ? filter : "All files|*.*",
                Multiselect = multi,
                Title = title.Length > 0 ? title : "Open",
            };
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return null;
            if (!multi) return dlg.FileName;
            var arr = new JsonArray();
            foreach (var f in dlg.FileNames) arr.Add(f);
            return arr;
        }
        var form = WindowHost.Form;
        if (form is { InvokeRequired: true }) return form.Invoke(Result);
        return Result();
    }
    public static object? DialogSave(JsonObject a)
    {
        var options = Json.Obj(a, "options");
        var filter = "";
        var title = "";
        var defaultPath = "";
        if (options != null)
        {
            title = Json.Str(options, "title");
            defaultPath = Json.Str(options, "defaultPath");
            if (options["filters"] is JsonArray filters && filters.Count > 0 && filters[0] is JsonObject f)
            {
                var name = Json.Str(f, "name", "Files");
                var exts = string.Join(";", (f["extensions"] as JsonArray ?? new JsonArray())
                    .Select(x => x?.GetValue<string>() ?? "").Where(x => x.Length > 0).Select(x => "*." + x.TrimStart('*', '.')));
                filter = $"{name}|{exts}";
            }
        }
        string? Result()
        {
            using var dlg = new System.Windows.Forms.SaveFileDialog
            {
                Filter = filter.Length > 0 ? filter : "All files|*.*",
                Title = title.Length > 0 ? title : "Save",
                FileName = defaultPath,
            };
            return dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK ? dlg.FileName : null;
        }
        var form = WindowHost.Form;
        if (form is { InvokeRequired: true }) return form.Invoke(Result);
        return Result();
    }
    public static object? DialogMessage(JsonObject a)
    {
        var text = Json.Str(a, "message");
        var title = Json.Str(a, "title", "NuansaKits");
        var buttons = Json.Str(a, "buttons", "Ok").ToLowerInvariant();
        System.Windows.Forms.DialogResult Result()
        {
            var b = buttons == "yesno" ? System.Windows.Forms.MessageBoxButtons.YesNo : System.Windows.Forms.MessageBoxButtons.OK;
            var r = System.Windows.Forms.MessageBox.Show(text, title, b);
            return r;
        }
        var form = WindowHost.Form;
        var value = form is { InvokeRequired: true } ? (System.Windows.Forms.DialogResult)form.Invoke(Result)! : Result();
        return buttons == "yesno" ? value == System.Windows.Forms.DialogResult.Yes : value == System.Windows.Forms.DialogResult.OK;
    }
    public static object? OpenUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "http" && uri.Scheme != "https" && uri.Scheme != "mailto"))
            throw BridgeError.Err("Invalid URL: " + url);
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); } catch { }
        return null;
    }
    public static object? Reveal(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) throw BridgeError.Err("Path not found: " + path);
        try { Process.Start("explorer.exe", File.Exists(path) ? $"/select,\"{path}\"" : $"\"{path}\""); } catch { }
        return null;
    }
    // ---- images -------------------------------------------------------------
    public static object ImageFromPath(string path)
    {
        if (!File.Exists(path)) throw BridgeError.Err($"image not found: {path}");
        using var bmp = new Bitmap(path);
        var loaded = new ImageResource { Width = bmp.Width, Height = bmp.Height, Rgba = ToRgba(bmp) };
        lock (Gate)
        {
            var rid = nextRid++;
            Images[rid] = loaded;
            return rid;
        }
    }
    public static object ImageNew(JsonObject a)
    {
        var width = (int)Json.Long(a, "width");
        var height = (int)Json.Long(a, "height");
        if (width <= 0 || height <= 0) throw BridgeError.Err("Invalid image size");
        var rgba = ReadBytes(a.TryGetPropertyValue("rgba", out var r) ? r : null);
        if (rgba.Length == 0) rgba = new byte[width * height * 4];
        else if (rgba.Length != width * height * 4) throw BridgeError.Err("Invalid image data");
        lock (Gate)
        {
            var rid = nextRid++;
            Images[rid] = new ImageResource { Width = width, Height = height, Rgba = rgba };
            return rid;
        }
    }
    public static object ImageFromBytes(JsonObject a)
    {
        var bytes = ReadBytes(a.TryGetPropertyValue("bytes", out var b) ? b : null);
        if (bytes.Length == 0) throw BridgeError.Err("Empty image data");
        try
        {
            using var ms = new MemoryStream(bytes);
            using var bmp = new Bitmap(ms);
            var loaded = new ImageResource { Width = bmp.Width, Height = bmp.Height, Rgba = ToRgba(bmp) };
            lock (Gate)
            {
                var rid = nextRid++;
                Images[rid] = loaded;
                return rid;
            }
        }
        catch (Exception ex) { throw BridgeError.Err("Invalid image data: " + ex.Message); }
    }
    public static object ImageRgba(JsonObject a)
    {
        var rid = (int)Json.Long(a, "rid");
        ImageResource res;
        lock (Gate)
        {
            if (!Images.TryGetValue(rid, out res!)) throw BridgeError.Err("Invalid resource id");
        }
        // Returning int[] serialises as a JSON array; byte[] would base64-encode.
        var output = new int[res.Rgba.Length];
        for (var i = 0; i < output.Length; i++) output[i] = res.Rgba[i];
        return output;
    }
    public static object ImageSize(JsonObject a)
    {
        var rid = (int)Json.Long(a, "rid");
        ImageResource res;
        lock (Gate)
        {
            if (!Images.TryGetValue(rid, out res!)) throw BridgeError.Err("Invalid resource id");
        }
        return new JsonObject { ["width"] = res.Width, ["height"] = res.Height };
    }
    public static object? ResourceClose(JsonObject a)
    {
        var rid = (int)Json.Long(a, "rid");
        lock (Gate)
        {
            Images.Remove(rid);
            RidRegistry.Remove(rid);
        }
        return null;
    }
    static byte[] ReadBytes(JsonNode? node)
    {
        if (node is JsonArray arr)
        {
            var list = new List<byte>(arr.Count);
            foreach (var n in arr)
            {
                if (n is JsonArray nested)
                {
                    foreach (var x in nested) list.Add((byte)Json.Long(new JsonObject { ["v"] = x?.DeepClone() }, "v"));
                }
                else list.Add((byte)Json.Long(new JsonObject { ["v"] = n?.DeepClone() }, "v"));
            }
            return list.ToArray();
        }
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s))
            {
                try { return Convert.FromBase64String(s); } catch { }
                // object with numeric keys, produced when JS passes a Uint8Array
                try
                {
                    var obj = JsonNode.Parse(s) as JsonObject;
                    if (obj != null) return ReadBytes(obj);
                }
                catch { }
            }
            if (v.TryGetValue<System.Text.Json.JsonElement>(out var el) && el.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                return ReadBytes(JsonNode.Parse(el.GetRawText()));
            }
        }
        if (node is JsonObject obj2)
        {
            var values = new List<(int key, byte value)>();
            foreach (var kv in obj2)
                if (int.TryParse(kv.Key, out var k)) values.Add((k, (byte)Json.Long(new JsonObject { ["v"] = kv.Value?.DeepClone() }, "v")));
            values.Sort((a, b) => a.key.CompareTo(b.key));
            return values.Select(x => x.value).ToArray();
        }
        return Array.Empty<byte>();
    }
    static byte[] ToRgba(Bitmap source)
    {
        using var argb = source.Clone(new Rectangle(0, 0, source.Width, source.Height), PixelFormat.Format32bppArgb);
        var data = argb.LockBits(new Rectangle(0, 0, argb.Width, argb.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var stride = data.Stride;
            var raw = new byte[stride * argb.Height];
            Marshal.Copy(data.Scan0, raw, 0, raw.Length);
            var rgba = new byte[argb.Width * argb.Height * 4];
            for (var y = 0; y < argb.Height; y++)
            for (var x = 0; x < argb.Width; x++)
            {
                var si = y * stride + x * 4;
                var di = (y * argb.Width + x) * 4;
                rgba[di + 0] = raw[si + 2];
                rgba[di + 1] = raw[si + 1];
                rgba[di + 2] = raw[si + 0];
                rgba[di + 3] = raw[si + 3];
            }
            return rgba;
        }
        finally { argb.UnlockBits(data); }
    }
    internal static readonly Dictionary<int, string> RidRegistry = new();
}
