using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
namespace NkHost;
/// <summary>
/// Main window. Mirrors the recovered Tauri window definition:
/// title "NuansaKits", 1440x900 inner size, decorations off, transparent titlebar
/// handled by the React shell via `data-tauri-drag-region`.
/// </summary>
public sealed class MainForm : Form
{
    const int WM_NCHITTEST = 0x0084;
    const int WM_GETMINMAXINFO = 0x0024;
    const int WM_SYSCOMMAND = 0x0112;
    const int SC_SIZE = 0xF000;
    const int HTCLIENT = 1;
    const int HTLEFT = 10, HTRIGHT = 11, HTTOP = 12, HTTOPLEFT = 13,
              HTTOPRIGHT = 14, HTBOTTOM = 15, HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17;
    const int ResizeBorder = 6;
    const int SW_RESTORE = 9;
    const int SW_MINIMIZE = 6;
    [DllImport("user32.dll")]
    static extern bool ReleaseCapture();
    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
    [DllImport("user32.dll")]
    static extern bool FlashWindowEx(ref FLASHWINFO pwfi);
    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr hWnd);
    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int x; public int y; }
    [StructLayout(LayoutKind.Sequential)]
    struct MINMAXINFO { public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize; }
    [StructLayout(LayoutKind.Sequential)]
    struct FLASHWINFO
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }
    readonly AppState state = new();
    readonly TauriBridge bridge;
    WebView2 web = null!;
    readonly Dictionary<string, JsonNode?> windowOptions = new(StringComparer.Ordinal);
    Rectangle restoreBounds;
    FormWindowState restoreState = FormWindowState.Normal;
    bool fullscreen;
    bool loading;
    public bool Decorated { get; private set; } = false;
    public bool Shadow { get; set; } = true;
    public bool AlwaysOnBottom { get; set; }
    public bool Fullscreen => fullscreen;
    bool resizable = true;
    public bool Resizable { get => resizable; set => resizable = value; }
    public string AppTheme { get; private set; } = "dark";
    public void CenterWindow() => CenterToScreen();
    public MainForm()
    {
        Text = "NuansaKits";
        FormBorderStyle = FormBorderStyle.None;
        MinimumSize = new Size(960, 600);
        Size = new Size(1440, 900);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(0x0e, 0x0f, 0x11);
        DoubleBuffered = true;
        KeyPreview = true;
        state.ResourceDir = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        state.Settings = SettingsStore.Load(state);
        Program.State = state;
        ProgramState.Current = state;
        Workspace.Seed(state);
        bridge = new TauriBridge(state, new BridgeCtx
        {
            EmitToWeb = (json) => EmitRaw(json),
            PostJsonToWeb = (obj) => EmitRaw(obj.ToJsonString()),
            ResolveIpc = () => { },
            AssetProtocol = (p) => p,
        });
        Program.Bridge = bridge;
        bridge.Emit += (name, payload) => EmitRaw(EventEnvelope(name, payload));
        Resize += (_, _) => PublishEvent("tauri://resize", new JsonObject { ["width"] = ClientSize.Width, ["height"] = ClientSize.Height });
        Move += (_, _) => PublishEvent("tauri://move", new JsonObject { ["x"] = Left, ["y"] = Top });
        Activated += (_, _) => PublishEvent("tauri://focus", null);
        Deactivate += (_, _) => PublishEvent("tauri://blur", null);
        Shown += async (_, _) => await BootAsync();
    }
    void EmitRaw(string json)
    {
        try
        {
            if (web == null || loading) return;
            if (web.InvokeRequired)
            {
                web.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (web.CoreWebView2 != null) web.CoreWebView2.PostWebMessageAsJson(json);
                    }
                    catch (Exception ex) { Log.Write("ipc", "post-bg failed: " + ex.Message); }
                }));
                return;
            }
            if (web.CoreWebView2 == null) return;
            web.CoreWebView2.PostWebMessageAsJson(json);
        }
        catch (Exception ex)
        {
            Log.Write("ipc", "post failed: " + ex.Message);
        }
    }
    public void PublishEvent(string eventName, object? payload) =>
        EmitRaw(EventEnvelope(eventName, payload));
    static string EventEnvelope(string eventName, object? payload)
    {
        // Event payloads travel as JSON values. Keep `id: 0` so the Tauri API
        // event dispatcher routes them through its regular listeners (the shim
        // replaces this with the per-listener registration id when delivering).
        var env = new JsonObject
        {
            ["type"] = "tauri://event",
            ["event"] = eventName,
            ["id"] = 0,
            ["payload"] = payload == null ? null : Json.ToNode(payload),
        };
        return env.ToJsonString();
    }
    async Task BootAsync()
    {
        var udf = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "dev.nuansakits.ade", "EBWebView");
        Directory.CreateDirectory(udf);
        var env = await CoreWebView2Environment.CreateAsync(null, udf, new CoreWebView2EnvironmentOptions
        {
            AdditionalBrowserArguments = "--disable-features=msWebOOUI,msPdfOOUI,msSmartScreenProtection",
        });
        loading = true;
        web = new WebView2 { Dock = DockStyle.Fill };
        Controls.Add(web);
        await web.EnsureCoreWebView2Async(env);
        var core = web.CoreWebView2;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.IsSwipeNavigationEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.SetVirtualHostNameToFolderMapping("tauri.localhost", state.ResourceDir,
            CoreWebView2HostResourceAccessKind.Allow);
        core.SetVirtualHostNameToFolderMapping("asset.localhost", state.ResourceDir,
            CoreWebView2HostResourceAccessKind.Allow);
        // Scripts the original Tauri runtime injects before the app bundle:
        // 1. the IPC/event shim, 2. the drag-region/double-click script recovered
        // from `.rdata` (app/init/tauri-drag-region.js, with osName = 'windows'),
        // 3. the app's own scripts.
        await core.AddScriptToExecuteOnDocumentCreatedAsync(TauriShim.Build());
        var dragPath = Path.Combine(state.ResourceDir, "init", "tauri-drag-region.js");
        if (File.Exists(dragPath))
            await core.AddScriptToExecuteOnDocumentCreatedAsync(File.ReadAllText(dragPath));
        core.WebMessageReceived += OnWebMessage;
        core.NavigationStarting += (_, e) =>
        {
            if (!e.Uri.StartsWith("http://tauri.localhost", StringComparison.OrdinalIgnoreCase) &&
                !e.Uri.StartsWith("https://tauri.localhost", StringComparison.OrdinalIgnoreCase))
            {
                e.Cancel = true;
                try { Process.Start(new ProcessStartInfo(e.Uri) { UseShellExecute = true }); } catch { }
            }
        };
        core.Navigate("http://tauri.localhost/index.html");
        loading = false;
    }
    void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        JsonObject? msg;
        try { msg = JsonNode.Parse(e.WebMessageAsJson) as JsonObject; }
        catch (Exception ex) { Log.Write("ipc", "bad message: " + ex.Message); return; }
        if (msg == null) return;
        var kind = Json.Str(msg, "type");
        Log.Write("ipc", "recv " + kind + " " + Json.Str(msg, "command"));
        switch (kind)
        {
            case "init":
                EmitRaw(new JsonObject { ["type"] = "init-ack" }.ToJsonString());
                break;
            case "invoke":
            {
                var callback = Json.Long(msg, "callback");
                var cmd = Json.Str(msg, "command");
                var args = Json.Obj(msg, "args") ?? new JsonObject();
                _ = Task.Run(() =>
                {
                    JsonObject reply;
                    try
                    {
                        var result = bridge.Invoke(cmd, args);
                        reply = new JsonObject
                        {
                            ["type"] = "invoke-reply",
                            ["callback"] = callback,
                            ["ok"] = true,
                            ["data"] = result == null ? null : Json.ToNode(result),
                        };
                    }
                    catch (BridgeError be)
                    {
                        Log.Write("ipc", $"{cmd} -> {be.Message}");
                        reply = new JsonObject
                        {
                            ["type"] = "invoke-reply",
                            ["callback"] = callback,
                            ["ok"] = false,
                            ["error"] = new JsonObject { ["code"] = be.Code, ["message"] = be.Message },
                        };
                    }
                    catch (Exception ex)
                    {
                        Log.Write("ipc", $"{cmd} -> {ex.GetType().Name}: {ex.Message}");
                        reply = new JsonObject
                        {
                            ["type"] = "invoke-reply",
                            ["callback"] = callback,
                            ["ok"] = false,
                            ["error"] = new JsonObject { ["message"] = ex.Message, ["kind"] = "Error" },
                        };
                    }
                    EmitRaw(reply.ToJsonString());
                });
                break;
            }
            default:
                Log.Write("ipc", "unknown message type " + kind);
                break;
        }
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyDwm();
    }
    void ApplyDwm()
    {
        int dark = AppTheme == "light" ? 0 : 1;
        DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
        int caption = BackColor.ToArgb() & 0x00FFFFFF;
        DwmSetWindowAttribute(Handle, 35, ref caption, sizeof(int));
        int corner = 1;
        try { DwmSetWindowAttribute(Handle, 33, ref corner, sizeof(int)); } catch { }
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_GETMINMAXINFO && !fullscreen)
        {
            base.WndProc(ref m);
            var info = Marshal.PtrToStructure<MINMAXINFO>(m.LParam);
            var screen = Screen.FromHandle(Handle);
            var wa = screen.WorkingArea;
            var b = screen.Bounds;
            info.ptMaxPosition.x = wa.Left - b.Left;
            info.ptMaxPosition.y = wa.Top - b.Top;
            info.ptMaxSize.x = wa.Width;
            info.ptMaxSize.y = wa.Height;
            info.ptMinTrackSize.x = MinimumSize.Width;
            info.ptMinTrackSize.y = MinimumSize.Height;
            Marshal.StructureToPtr(info, m.LParam, false);
            return;
        }
        if (m.Msg == WM_NCHITTEST && !fullscreen && Decorated == false && Resizable && WindowState != FormWindowState.Maximized)
        {
            base.WndProc(ref m);
            if ((int)m.Result == HTCLIENT)
            {
                var p = new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF));
                var cp = PointToClient(p);
                var edge = ResizeHit(cp);
                if (edge != 0) { m.Result = (IntPtr)edge; }
            }
            return;
        }
        base.WndProc(ref m);
    }
    int ResizeHit(Point p)
    {
        bool left = p.X <= ResizeBorder, right = p.X >= ClientSize.Width - ResizeBorder;
        bool top = p.Y <= ResizeBorder, bottom = p.Y >= ClientSize.Height - ResizeBorder;
        if (top && left) return HTTOPLEFT;
        if (top && right) return HTTOPRIGHT;
        if (bottom && left) return HTBOTTOMLEFT;
        if (bottom && right) return HTBOTTOMRIGHT;
        if (left) return HTLEFT;
        if (right) return HTRIGHT;
        if (top) return HTTOP;
        if (bottom) return HTBOTTOM;
        return 0;
    }
    public void DoMinimize() => WindowState = FormWindowState.Minimized;
    public void DoToggleMaximize()
    {
        if (fullscreen) SetFullscreen(false);
        WindowState = WindowState == FormWindowState.Maximized
            ? FormWindowState.Normal : FormWindowState.Maximized;
    }
    public void DoStartDrag()
    {
        if (WindowState == FormWindowState.Maximized || fullscreen) return;
        ReleaseCapture();
        SendMessage(Handle, 0x00A1, (IntPtr)2, IntPtr.Zero);
    }
    public void DoStartResize(string direction)
    {
        if (!Resizable || fullscreen) return;
        var dir = (direction ?? "").ToLowerInvariant() switch
        {
            "east" => 2,
            "west" => 1,
            "north" => 3,
            "northwest" => 4,
            "northeast" => 5,
            "south" => 6,
            "southwest" => 7,
            "southeast" => 8,
            _ => 0,
        };
        if (dir == 0) return;
        ReleaseCapture();
        SendMessage(Handle, WM_SYSCOMMAND, (IntPtr)(SC_SIZE | dir), IntPtr.Zero);
    }
    public new void Close() => base.Close();
    public void DoDestroy() => Application.Exit();
    public new void Hide() => base.Hide();
    public new void Show() => base.Show();
    public void SetDecorated(bool decorated)
    {
        Decorated = decorated;
        if (!decorated) FormBorderStyle = FormBorderStyle.None;
        else FormBorderStyle = resizable ? FormBorderStyle.Sizable : FormBorderStyle.FixedSingle;
        var bounds = Bounds;
        Bounds = bounds;
    }
    public void SetFullscreen(bool on)
    {
        if (fullscreen == on) return;
        if (on)
        {
            restoreBounds = Bounds;
            restoreState = WindowState;
            fullscreen = true;
            WindowState = FormWindowState.Normal;
            var screen = Screen.FromHandle(Handle);
            Bounds = screen.Bounds;
        }
        else
        {
            fullscreen = false;
            Bounds = restoreBounds;
            WindowState = restoreState;
        }
    }
    public void SetTheme(string value)
    {
        AppTheme = value == "light" ? "light" : "dark";
        var light = AppTheme == "light";
        BackColor = light ? Color.FromArgb(0xf4, 0xf4, 0xf6) : Color.FromArgb(0x0e, 0x0f, 0x11);
        ApplyDwm();
        PublishEvent("tauri://theme-changed", new JsonObject { ["theme"] = AppTheme });
    }
    public void SetBackgroundColor(JsonNode? value)
    {
        Color? color = null;
        if (value is JsonObject o)
        {
            var r = (int)Json.Long(o, "r", -1);
            var g = (int)Json.Long(o, "g", -1);
            var b = (int)Json.Long(o, "b", -1);
            var a = (int)Json.Long(o, "a", 255);
            if (r >= 0 && g >= 0 && b >= 0) color = Color.FromArgb(a, r, g, b);
        }
        else if (value is JsonValue v && v.TryGetValue<string>(out var hex))
        {
            try { color = ColorTranslator.FromHtml(hex); } catch { }
        }
        if (color != null)
        {
            BackColor = color.Value;
            ApplyDwm();
        }
    }
    public void NoteWindowOption(string name, JsonNode? value)
    {
        windowOptions[name] = value?.DeepClone();
        if (name == "set_focusable")
        {
            // Best-effort WinForms equivalent: WS_EX_NOACTIVATE toggling is not
            // exposed directly, so nothing to do beyond retaining the state.
        }
    }
    public void FlashAttention()
    {
        try
        {
            var info = new FLASHWINFO
            {
                cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
                hwnd = Handle,
                dwFlags = 0x0000000C, // FLASHW_ALL
                uCount = 3,
                dwTimeout = 0,
            };
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            SetForegroundWindow(Handle);
            FlashWindowEx(ref info);
        }
        catch { }
    }
}
