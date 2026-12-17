using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace NkHost;

static class Program
{
    public static TauriBridge? Bridge;
    public static AppState State = new();

    [DllImport("kernel32.dll")]
    static extern bool AttachConsole(int dwProcessId);

    static int CliError(string message, int code = 1)
    {
        Console.Error.WriteLine(message);
        return code;
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length > 0)
        {
            AttachConsole(-1);
            var cli = TryRunCli(args, out var exitCode);
            if (cli) return exitCode;
        }

        ApplicationConfiguration.Initialize();
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        var form = new MainForm();
        WindowHost.Attach(form);
        WindowHost.HandleArgs(args);
        Application.Run(form);
        return 0;
    }

    /// <summary>Command-line helpers recovered from the string table of the original:
    /// `--version`, `--attach-obj &lt;avatar-id&gt; &lt;file.obj&gt;`,
    /// `--export-avatar &lt;Workspace.Path.To.Model&gt; &lt;Label&gt;`,
    /// `--mcp-tools &lt;command&gt; [args...]`,
    /// `--api-smoke &lt;openai|anthropic&gt; &lt;baseUrl&gt; &lt;model&gt;`.
    /// Clone-only `--dev-local` keeps the offline verification profile.</summary>
    static bool TryRunCli(string[] args, out int exitCode)
    {
        exitCode = 0;
        switch (args[0])
        {
            case "--version":
            case "-V":
                Console.WriteLine("nuansakits 0.2.36");
                return true;
            case "--dev-local":
                Environment.SetEnvironmentVariable("NK_DEV_LOCAL", "1");
                return false;
            case "--attach-obj":
                if (args.Length < 3)
                {
                    exitCode = CliError("usage: nuansakits --attach-obj <avatar-id> <file.obj>");
                    return true;
                }
                return RunCli(out exitCode, () =>
                {
                    var s = LoadCliState();
                    var result = Avatar.AttachObj(s, args[1], args[2]);
                    Console.WriteLine(result is JsonNode node ? node.ToJsonString() : "ok");
                });
            case "--export-avatar":
                if (args.Length < 3)
                {
                    exitCode = CliError("usage: nuansakits --export-avatar <Workspace.Path.To.Model> <Label>");
                    return true;
                }
                return RunCli(out exitCode, () =>
                {
                    var s = LoadCliState();
                    var bridge = new TauriBridge(s, new BridgeCtx
                    {
                        EmitToWeb = _ => { },
                        PostJsonToWeb = _ => { },
                        ResolveIpc = () => { },
                        AssetProtocol = p => p,
                    });
                    bridge.Emit += (name, payload) =>
                    {
                        if (name == "avatar://progress") Console.Error.WriteLine("  " + (payload?.ToString() ?? ""));
                    };
                    var result = Avatar.Export(s, args[1], args[2], bridge);
                    Console.WriteLine(result.ToJsonString());
                });
            case "--mcp-tools":
                if (args.Length < 2)
                {
                    exitCode = CliError("usage: nuansakits --mcp-tools <command> [args…]");
                    return true;
                }
                return RunCli(out exitCode, () =>
                {
                    var s = LoadCliState();
                    var studio = Studio.Active ?? throw BridgeError.Err("Connect Roblox Studio first.");
                    var name = args[1];
                    JsonObject toolArgs;
                    if (args.Length == 2)
                        toolArgs = new JsonObject();
                    else
                    {
                        var joined = string.Join(" ", args.Skip(2));
                        toolArgs = JsonNode.Parse(joined) as JsonObject ?? new JsonObject { ["input"] = joined };
                    }
                    var result = studio.Call(name, toolArgs);
                    Console.WriteLine(result?.ToJsonString() ?? "null");
                });
            case "--api-smoke":
                if (args.Length < 4)
                {
                    exitCode = CliError("usage: --api-smoke <openai|anthropic> <baseUrl> <model>");
                    return true;
                }
                return RunCli(out exitCode, () => ApiSmoke(args[1], args[2], args[3]));
            default:
                exitCode = CliError("Unknown option " + args[0]);
                return true;
        }
    }

    static bool RunCli(out int exitCode, Action action)
    {
        try
        {
            action();
            exitCode = 0;
        }
        catch (BridgeError be)
        {
            exitCode = CliError(be.Message);
        }
        catch (Exception ex)
        {
            exitCode = CliError(ex.Message);
        }
        return true;
    }

    static AppState LoadCliState()
    {
        var s = new AppState { ResourceDir = Path.Combine(AppContext.BaseDirectory, "wwwroot") };
        s.Settings = SettingsStore.Load(s);
        Program.State = s;
        ProgramState.Current = s;
        Workspace.Seed(s);
        return s;
    }

    static void ApiSmoke(string kind, string baseUrl, string model)
    {
        var providerKind = kind.ToLowerInvariant();
        if (providerKind != "openai" && providerKind != "anthropic")
            throw BridgeError.Err("usage: --api-smoke <openai|anthropic> <baseUrl> <model>");
        var key = providerKind == "anthropic"
            ? (Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY") ?? Environment.GetEnvironmentVariable("NUANSAKITS_API_KEY"))
            : (Environment.GetEnvironmentVariable("OPENAI_API_KEY") ?? Environment.GetEnvironmentVariable("NUANSAKITS_API_KEY"));
        var settings = SettingsStore.Defaults();
        settings["agent"] = "api";
        settings["apiModel"] = model;
        var provider = new JsonObject
        {
            ["id"] = "smoke",
            ["name"] = providerKind == "anthropic" ? "Anthropic" : "OpenAI",
            ["kind"] = providerKind,
            ["baseUrl"] = baseUrl,
            ["models"] = new JsonArray(new JsonObject { ["id"] = model, ["name"] = model, ["context"] = 0, ["enabled"] = true }),
            ["enabled"] = true,
            ["hasKey"] = !string.IsNullOrEmpty(key),
        };
        settings["providers"] = new JsonArray(provider);
        var s = new AppState { ResourceDir = Path.Combine(AppContext.BaseDirectory, "wwwroot"), Settings = settings };
        if (!string.IsNullOrEmpty(key)) CredStore.Write(Providers.CredentialService, "smoke", key);
        Program.State = s;
        ProgramState.Current = s;
        var bridge = new TauriBridge(s, new BridgeCtx
        {
            EmitToWeb = _ => { },
            PostJsonToWeb = _ => { },
            ResolveIpc = () => { },
            AssetProtocol = p => p,
        });
        bridge.Emit += (name, payload) =>
        {
            if (name != "agent://update" || payload is not JsonObject po) return;
            var update = po["update"] as JsonObject;
            var chunk = update?["content"]?["text"]?.GetValue<string>() ?? "";
            if (chunk.Length > 0) Console.WriteLine(chunk);
        };
        var reply = Agent.Prompt(s, new JsonObject { ["sessionId"] = "", ["threadId"] = "", ["text"] = "Reply with exactly: OK", ["verify"] = false },
            new BridgeCtx { EmitToWeb = _ => { }, PostJsonToWeb = _ => { }, ResolveIpc = () => { }, AssetProtocol = p => p }, bridge);
        Console.WriteLine("session=" + (reply as JsonObject)?["sessionId"] + " stop=" + (reply as JsonObject)?["stopReason"]);
    }
}

/// <summary>
/// Gives Commands access to the live window for the window plugin surface.
/// </summary>
public static class WindowHost
{
    static MainForm? form;
    public static void Attach(MainForm f) => form = f;
    public static MainForm? Form => form;

    public static void HandleArgs(string[] args)
    {
        foreach (var a in args)
        {
            if (a == "--dev-local") Environment.SetEnvironmentVariable("NK_DEV_LOCAL", "1");
        }
    }
}
