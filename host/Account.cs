using System.Runtime.InteropServices;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
namespace NkHost;
/// <summary>
/// NuansaKits account (`src\account.rs`). Protocol recovered from the binary:
///   • sign-in opens /auth/app/start?port=&amp;state=&amp;challenge= on a loopback listener
///   • the web app calls back with ?code=, exchanged at /api/app/token
///   • token stored in Windows Credential Manager ("Credential Manager: ")
///   • all later calls use Authorization: Bearer
///   • /api/app/status?version=&amp;arch= drives update + ban + guild gating
///   • /api/app/logout, /api/app/wallet, /api/app/redeem, /api/app/purchase,
///     /api/app/topups
/// Requests go to the server configured in NuansaKits (nuansakits.dev). When it is
/// unreachable the clone returns the exact offline shape the bundle renders.
/// </summary>
public static class Account
{
    public const string InviteUrl = "https://discord.gg/jBdejVAcEd";
    const string Server = "https://www.nuansakits.dev";
    const string CredentialService = "NuansaKits.Account";
    const string CredentialUser = "session";
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    static readonly object LoginGate = new();
    static CancellationTokenSource? loginCts;
    public static string? Token(AppState s)
    {
        if (s.Token != null) return s.Token;
        s.Token = CredStore.Read(CredentialService, CredentialUser);
        return s.Token;
    }
    public static JsonObject Status(AppState s)
    {
        var version = "0.2.36";
        var arch = Environment.Is64BitOperatingSystem ? "x86_64" : "i686";
        if (DevLocal)
            return DevProfile(version);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{Server}/api/app/status?version={version}&os=windows&arch={arch}");
            var token = Token(s);
            if (token != null) req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            req.Headers.UserAgent.ParseAdd($"NuansaKits/{version}");
            using var res = Http.Send(req);
            if (!res.IsSuccessStatusCode)
            {
                var body = res.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                return Offline($"The NuansaKits server returned {(int)res.StatusCode}.", version);
            }
            var text = res.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (JsonNode.Parse(text) is JsonObject obj)
            {
                obj["server"] = Server;
                obj["version"] = version;
                return obj;
            }
            return Offline("The NuansaKits server returned an empty answer.", version);
        }
        catch (Exception ex)
        {
            return Offline("Can't reach the NuansaKits server. Check your connection.", version);
        }
    }
    /// <summary>Explicit opt-in local profile (`NK_DEV_LOCAL=1` or `--dev-local`).
    /// Lets the UI run fully offline without a Discord membership; never used
    /// unless the operator asks for it.</summary>
    public static bool DevLocal =>
        Environment.GetEnvironmentVariable("NK_DEV_LOCAL") == "1" ||
        Environment.GetCommandLineArgs().Contains("--dev-local");
    static JsonObject DevProfile(string version) => new()
    {
        ["offline"] = false,
        ["server"] = Server,
        ["version"] = version,
        ["auth"] = new JsonObject
        {
            ["state"] = "ok",
            ["invite"] = InviteUrl,
            ["previousVersion"] = null,
            ["user"] = new JsonObject
            {
                ["id"] = 1,
                ["discordId"] = "0",
                ["username"] = "local",
                ["displayName"] = "Local",
                ["avatar"] = "https://cdn.discordapp.com/embed/avatars/0.png",
                ["role"] = "admin",
                ["banReason"] = null,
            },
        },
        ["update"] = new JsonObject
        {
            ["current"] = version,
            ["latest"] = null,
            ["behind"] = 0,
            ["maxBehind"] = 3,
            ["forced"] = false,
        },
    };
    static JsonObject Offline(string reason, string version, string? detail = null) => new()
    {
        ["offline"] = true,
        ["reason"] = detail ?? reason,
        ["server"] = Server,
        ["version"] = version,
        ["auth"] = new JsonObject
        {
            ["state"] = "ok",
            ["invite"] = InviteUrl,
            ["user"] = null,
        },
        ["update"] = new JsonObject
        {
            ["current"] = version,
            ["latest"] = null,
            ["behind"] = 0,
            ["maxBehind"] = 3,
            ["forced"] = false,
        },
    };
    /// <summary>Loopback OAuth-style flow: opens the browser, waits for the code.</summary>
    public static object Login(AppState s, BridgeCtx ctx, TauriBridge bridge)
    {
        var cts = new CancellationTokenSource();
        lock (LoginGate)
        {
            loginCts?.Cancel();
            loginCts = cts;
        }
        var listener = new HttpListener();
        var port = FreePort();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var url = $"{Server}/auth/app/start?port={port}&state={state}&challenge={challenge}";
        try
        {
            if (cts.IsCancellationRequested) throw BridgeError.Err("canceled");
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { throw BridgeError.Err("Could not open the browser: " + ex.Message); }
            var contextTask = listener.GetContextAsync();
            using var onCancel = cts.Token.Register(() => { try { listener.Stop(); } catch { } });
            var timeout = Task.Delay(TimeSpan.FromMinutes(5), cts.Token);
            var finished = Task.WhenAny(contextTask, timeout).GetAwaiter().GetResult();
            if (cts.IsCancellationRequested) throw BridgeError.Err("canceled");
            if (finished != contextTask) throw BridgeError.Err("timeout");
            HttpListenerContext request;
            try { request = contextTask.GetAwaiter().GetResult(); }
            catch when (cts.IsCancellationRequested) { throw BridgeError.Err("canceled"); }
            var query = request.Request.QueryString;
            var code = query["code"];
            if (string.IsNullOrEmpty(code) || query["state"] != state)
            {
                Respond(request, 400, "no_code");
                throw BridgeError.Err("denied");
            }
            if (cts.IsCancellationRequested) throw BridgeError.Err("canceled");
            var payload = new JsonObject
            {
                ["code"] = code,
                ["verifier"] = verifier,
                ["device"] = Environment.MachineName,
                ["hwid"] = HardwareId(),
            };
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{Server}/api/app/token")
            {
                Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"),
            };
            using var res = Http.Send(req);
            var body = res.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (cts.IsCancellationRequested) throw BridgeError.Err("canceled");
            var obj = JsonNode.Parse(body) as JsonObject ?? new JsonObject();
            if (!res.IsSuccessStatusCode)
            {
                var errKey = Json.Str(obj, "error", Json.Str(obj, "code", "invalid_code"));
                throw BridgeError.Err(errKey.Length > 0 ? errKey : "invalid_code");
            }
            var token = Json.Str(obj, "token");
            if (token.Length == 0) throw BridgeError.Err(Json.Str(obj, "error", "invalid_code"));
            s.Token = token;
            CredStore.Write(CredentialService, CredentialUser, token);
            Respond(request, 200, "ok");
            return Status(s);
        }
        finally
        {
            lock (LoginGate)
            {
                if (ReferenceEquals(loginCts, cts)) loginCts = null;
            }
            try { listener.Stop(); } catch { }
            cts.Dispose();
        }
    }
    static int FreePort()
    {
        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }
    static void Respond(HttpListenerContext ctx, int code, string message)
    {
        try
        {
            var html = message == "ok"
                ? "<!doctype html><meta charset=utf-8><title>NuansaKits</title><body style=\"margin:0;min-height:100vh;display:grid;place-items:center;background:#0e0b1a;color:#f4f1ff;font:17px 'Segoe UI',sans-serif;text-align:center\"><div><h1 style=\"font-weight:600\">Kembali ke NuansaKits</h1><p style=\"color:#9a92b8\">Tab ini boleh ditutup. / You can close this tab and return to NuansaKits.</p></div><script>setTimeout(()=>window.close(),1500)</script>"
                : $"<!doctype html><meta charset=\"utf-8\"><title>NuansaKits</title><body style=\"background:#0e0f11;color:#e8eef8;font:14px system-ui;display:grid;place-items:center;height:100vh\">{message}</body>";
            var bytes = Encoding.UTF8.GetBytes(html);
            ctx.Response.StatusCode = code;
            ctx.Response.ContentType = "text/html; charset=utf-8";
            ctx.Response.ContentLength64 = bytes.Length;
            ctx.Response.OutputStream.Write(bytes);
            ctx.Response.Close();
        }
        catch { }
    }
    static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static string HardwareId()
    {
        var seed = $"{Environment.MachineName}|{Environment.OSVersion.VersionString}|{Environment.ProcessorCount}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(seed)))[..32].ToLowerInvariant();
    }
    public static object? Logout(AppState s)
    {
        var token = Token(s);
        if (token != null)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, $"{Server}/api/app/logout");
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                Http.Send(req);
            }
            catch { }
        }
        s.Token = null;
        CredStore.Delete(CredentialService, CredentialUser);
        return null;
    }
    public static object? CancelLogin(AppState s)
    {
        lock (LoginGate) loginCts?.Cancel();
        return null;
    }
    // ---- Roblox accounts (asset upload / download) ---------------------------
    public static JsonArray AddCookie(AppState s, string cookie)
    {
        cookie = cookie.Trim();
        if (!cookie.StartsWith(".ROBLOSECURITY=") && !cookie.StartsWith("_|WARNING"))
            throw BridgeError.Err("That doesn't look like a .ROBLOSECURITY cookie.");
        var value = cookie.StartsWith(".ROBLOSECURITY=") ? cookie[16..] : cookie;
        JsonObject? user = null;
        string? reject = null;
        try { user = RobloxAssetApi.For(s).Authenticated(value); }
        catch (Exception ex) { reject = ex.Message; }
        if (user == null)
        {
            var uid = RobloxAssetApi.For(s).LastHttpStatus;
            throw BridgeError.Err($"Roblox rejected the cookie ({uid}). It may be expired or logged out.");
        }
        var uidText = Json.Str(user, "id");
        if (uidText.Length == 0) throw BridgeError.Err("Roblox returned no user id");
        var accounts = s.Settings["accounts"] as JsonArray ?? new JsonArray();
        var id = "cookie-" + uidText;
        foreach (var n in accounts.ToList())
            if (n is JsonObject o && Json.Str(o, "id") == id) accounts.Remove(n);
        try { CredStore.WriteRaw(id, "cookie", value); }
        catch (Exception ex) { throw BridgeError.Err("Could not save to Credential Manager: " + ex.Message); }
        accounts.Add(new JsonObject
        {
            ["id"] = id,
            ["kind"] = "cookie",
            ["name"] = Json.Str(user, "name"),
            ["displayName"] = Json.Str(user, "displayName", Json.Str(user, "name")),
            ["userId"] = uidText,
            ["avatar"] = $"https://www.roblox.com/headshot-thumbnail/image?userId={uidText}&width=150&height=150&format=png",
            ["addedAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        });
        s.Settings["accounts"] = accounts;
        SettingsStore.Save(s, s.Settings);
        return accounts;
    }
    public static JsonArray AddStudio(AppState s)
    {
        var studio = Studio.Active ?? throw BridgeError.Err("No Studio place is open.");
        var userId = studio.Call("execute_luau", new JsonObject
        {
            ["code"] = "return \"<<NK>>\" .. tostring(game:GetService(\"StudioService\"):GetUserId()) .. \"<<END>>\"",
        });
        if (userId == null) throw BridgeError.Err("Studio is not logged in");
        var accounts = s.Settings["accounts"] as JsonArray ?? new JsonArray();
        accounts.Add(new JsonObject
        {
            ["id"] = "studio-" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            ["kind"] = "studio",
            ["name"] = "Studio session",
            ["userId"] = "",
            ["displayName"] = "Studio session",
            ["addedAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        });
        s.Settings["accounts"] = accounts;
        SettingsStore.Save(s, s.Settings);
        return accounts;
    }
    public static JsonArray AddApiKey(AppState s, string key)
    {
        if (!key.Trim().StartsWith("RBX", StringComparison.OrdinalIgnoreCase) && key.Trim().Length < 20)
            throw BridgeError.Err("That doesn't look like an Open Cloud API key.");
        var api = RobloxAssetApi.For(s);
        var intro = api.Introspect(key.Trim());
        if (intro == null) throw BridgeError.Err("That doesn't look like an Open Cloud API key.");
        var scopes = intro["scopes"] as JsonArray;
        bool HasScope(string wanted) => scopes != null && scopes.Any(x =>
            (x is JsonValue v && v.TryGetValue<string>(out var sv) && sv == wanted) ||
            (x is JsonObject so && Json.Str(so, "scopeType") == wanted));
        if (!Json.Bool(intro, "enabled", true))
            throw BridgeError.Err("This API key is disabled. Enable it on Creator Dashboard → Open Cloud → API Keys.");
        if (Json.Bool(intro, "expired"))
            throw BridgeError.Err("This API key has expired. Create a new one on Creator Dashboard.");
        if (!HasScope("asset"))
            throw BridgeError.Err("This API key can't upload assets. Edit it on Creator Dashboard and add the Assets API with Read and Write.");
        var ownerId = Json.Str(intro, "authorizedUserId", Json.Str(intro, "ownerId"));
        if (ownerId.Length == 0) throw BridgeError.Err("Roblox didn't say which account owns this key.");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.Trim())))[..8].ToLowerInvariant();
        var id = "apikey-" + ownerId + "-" + hash;
        var accounts = s.Settings["accounts"] as JsonArray ?? new JsonArray();
        foreach (var n in accounts.ToList())
            if (n is JsonObject o && Json.Str(o, "id") == id) accounts.Remove(n);
        try { CredStore.WriteRaw(id, "apikey", key.Trim()); }
        catch (Exception ex) { throw BridgeError.Err("Could not save to Credential Manager: " + ex.Message); }
        accounts.Add(new JsonObject
        {
            ["id"] = id,
            ["kind"] = "apikey",
            ["name"] = Json.Str(intro, "name", "API key"),
            ["displayName"] = Json.Str(intro, "name", "API key"),
            ["userId"] = ownerId,
            ["creatorType"] = Json.Str(intro, "ownerType", "user"),
            ["creatorId"] = ownerId,
            ["creatorName"] = Json.Str(intro, "name", "API key"),
            ["scopes"] = scopes?.DeepClone(),
            ["addedAt"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        });
        s.Settings["accounts"] = accounts;
        SettingsStore.Save(s, s.Settings);
        return accounts;
    }
    public static JsonArray Remove(AppState s, string id)
    {
        var accounts = s.Settings["accounts"] as JsonArray ?? new JsonArray();
        foreach (var n in accounts.ToList())
            if (n is JsonObject o && Json.Str(o, "id") == id)
            {
                CredStore.DeleteRaw(id);
                accounts.Remove(n);
            }
        s.Settings["accounts"] = accounts;
        SettingsStore.Save(s, s.Settings);
        return accounts;
    }
    public static JsonArray Groups(AppState s, string userId)
    {
        var account = (s.Settings["accounts"] as JsonArray ?? new JsonArray())
            .OfType<JsonObject>()
            .FirstOrDefault(o => Json.Str(o, "kind") == "cookie");
        if (account == null) throw BridgeError.Err("Add a cookie account in Settings → Accounts to read groups.");
        var cookie = CredStore.ReadRaw(Json.Str(account, "id")) ?? Json.Str(account, "cookie");
        if (cookie.Length == 0) throw BridgeError.Err("The saved cookie is missing. Remove the account and add it again.");
        return RobloxAssetApi.For(s).Groups(cookie, userId, Json.Str(account, "userId"));
    }
}
/// <summary>
/// Windows Credential Manager wrapper matching the `keyring` crate v3.6.3 layout
/// recovered from the binary: target name `{user}.{service}`, username `{user}`,
/// comment `keyring v3.6.3`, UTF-16LE blob, CRED_PERSIST_ENTERPRISE (3). The real
/// install stores the NuansaKits login token as `session.NuansaKits.Account`.
/// </summary>
public static class CredStore
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct CREDENTIAL
    {
        public int Flags;
        public int Type;
        public string TargetName;
        public string Comment;
        public long LastWritten;
        public int CredentialBlobSize;
        public IntPtr CredentialBlob;
        public int Persist;
        public int AttributeCount;
        public IntPtr Attributes;
        public string TargetAlias;
        public string UserName;
    }
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CredWrite(ref CREDENTIAL cred, int flags);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CredRead(string target, int type, int flags, out IntPtr cred);
    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool CredFree(IntPtr cred);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CredDelete(string target, int type, int flags);
    public const string Comment = "keyring v3.6.3";
    static string TargetFor(string service, string user) =>
        service.StartsWith("LegacyGeneric:", StringComparison.Ordinal) ? service : $"{user}.{service}";
    public static void Write(string service, string user, string secret) =>
        WriteRaw(TargetFor(service, user), user, secret);
    public static string? Read(string service, string user) =>
        ReadRaw(TargetFor(service, user));
    public static void Delete(string service, string user) =>
        DeleteRaw(TargetFor(service, user));
    public static void WriteRaw(string target, string user, string secret)
    {
        var bytes = Encoding.Unicode.GetBytes(secret);
        var blob = Marshal.AllocHGlobal(Math.Max(1, bytes.Length));
        if (bytes.Length > 0) Marshal.Copy(bytes, 0, blob, bytes.Length);
        var cred = new CREDENTIAL
        {
            Type = 1,
            TargetName = target,
            Comment = Comment,
            CredentialBlobSize = bytes.Length,
            CredentialBlob = blob,
            Persist = 3,
            UserName = user,
            TargetAlias = "",
        };
        try
        {
            if (!CredWrite(ref cred, 0))
                throw new InvalidOperationException("CredWrite failed (" + Marshal.GetLastWin32Error() + ")");
        }
        finally { Marshal.FreeHGlobal(blob); }
    }
    public static string? ReadRaw(string target)
    {
        try
        {
            if (!CredRead(target, 1, 0, out var ptr)) return null;
            try
            {
                var cred = Marshal.PtrToStructure<CREDENTIAL>(ptr);
                if (cred.CredentialBlobSize <= 0 || cred.CredentialBlob == IntPtr.Zero) return null;
                var bytes = new byte[cred.CredentialBlobSize];
                Marshal.Copy(cred.CredentialBlob, bytes, 0, bytes.Length);
                if (bytes.Length % 2 != 0) return Encoding.UTF8.GetString(bytes);
                var uni = Encoding.Unicode.GetString(bytes);
                if (IsPrintableSecret(uni)) return uni;
                var utf8 = Encoding.UTF8.GetString(bytes);
                if (IsPrintableSecret(utf8)) return utf8;
                return uni;
            }
            finally { CredFree(ptr); }
        }
        catch { return null; }
    }
    public static void DeleteRaw(string target)
    {
        try { CredDelete(target, 1, 0); } catch { }
    }
    static bool IsPrintableSecret(string value)
    {
        if (value.Length == 0) return false;
        foreach (var c in value)
            if (c < 0x20 || c > 0x7e) return false;
        return true;
    }
}
