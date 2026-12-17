using System.Runtime.InteropServices;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
namespace NkHost;
/// <summary>
/// Provider registry (`settings.providers`). Endpoints recovered from the bundle:
/// openai, anthropic, deepseek, groq, moonshot, x.ai, google generative language,
/// openrouter, plus local Ollama (11434) and LM Studio (1234).
/// </summary>
public static class Providers
{
    public const string AnthropicVersion = "2023-06-01";
    static JsonArray List(AppState s) => s.Settings["providers"] as JsonArray ?? new JsonArray();
    static readonly (string Label, string Url, string[] Models)[] Catalogue =
    {
        ("Anthropic", "https://api.anthropic.com/v1", new[] { "claude-sonnet-4-5", "claude-opus-4-1" }),
        ("OpenAI", "https://api.openai.com/v1", new[] { "gpt-4.1", "gpt-5" }),
        ("DeepSeek", "https://api.deepseek.com/v1", new[] { "deepseek-chat", "deepseek-reasoner" }),
        ("Groq", "https://api.groq.com/openai/v1", new[] { "kimi-k2-0905", "qwen3-coder" }),
        ("Moonshot", "https://api.moonshot.ai/v1", new[] { "kimi-k2-0905" }),
        ("xAI", "https://api.x.ai/v1", new[] { "grok-4" }),
        ("Google", "https://generativelanguage.googleapis.com/v1beta/openai", new[] { "gemini-3.8-flash" }),
        ("OpenRouter", "https://openrouter.ai/api/v1", new[] { "anthropic/claude-sonnet-4.5" }),
        ("Ollama", "http://localhost:11434/v1", new string[0]),
        ("LM Studio", "http://localhost:1234/v1", new string[0]),
    };
    public const string CredentialService = "NuansaKits.Providers";
    public static string StoredKey(string providerId)
    {
        if (providerId.Length == 0) return "";
        return CredStore.Read(CredentialService, providerId);
    }
    public static JsonObject Save(AppState s, JsonObject? provider, JsonNode? apiKey)
    {
        var current = List(s);
        var next = provider == null ? new JsonObject() : (JsonObject)provider.DeepClone();
        var id = Json.Str(next, "id");
        if (id.Length == 0)
        {
            id = "p" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString("x");
            next["id"] = id;
        }
        // Keys never live in settings.json; they go to Credential Manager under
        // `{id}.NuansaKits.Providers` (keyring prompt).
        string? keyArg = null;
        if (apiKey is JsonValue kv && kv.TryGetValue<string>(out var key))
        {
            keyArg = key;
            if (key.Trim().Length > 0)
            {
                try { CredStore.Write(CredentialService, id, key.Trim()); }
                catch (Exception ex) { throw BridgeError.Err("Could not save the key to Credential Manager: " + ex.Message); }
                next["hasKey"] = true;
            }
            else
            {
                CredStore.Delete(CredentialService, id);
                next["hasKey"] = false;
            }
        }
        else
        {
            next["hasKey"] = StoredKey(id).Length > 0;
        }
        next.Remove("apiKey");
        if (keyArg == null)
        {
            // Preserve the stored key and its hasKey flag when the UI only edits
            // models/enabled toggles.
            var previous = current.OfType<JsonObject>().FirstOrDefault(o => Json.Str(o, "id") == id);
            if (previous != null && Json.Bool(previous, "hasKey") && StoredKey(id).Length > 0)
                next["hasKey"] = true;
        }
        var replacement = new JsonArray();
        var replaced = false;
        foreach (var node in current)
        {
            if (node is JsonObject o && Json.Str(o, "id") == id)
            {
                replacement.Add(next);
                replaced = true;
            }
            else replacement.Add(node?.DeepClone());
        }
        if (!replaced) replacement.Add(next);
        s.Settings["providers"] = replacement;
        SettingsStore.Save(s, s.Settings);
        return next;
    }
    public static object? Delete(AppState s, string id)
    {
        var next = new JsonArray();
        foreach (var node in List(s))
            if (node is not JsonObject o || Json.Str(o, "id") != id) next.Add(node?.DeepClone());
        CredStore.Delete(CredentialService, id);
        s.Settings["providers"] = next;
        SettingsStore.Save(s, s.Settings);
        return null;
    }
    public static JsonObject FetchModels(AppState s, string id)
    {
        var current = List(s);
        var provider = current.OfType<JsonObject>().FirstOrDefault(o => Json.Str(o, "id") == id)
                       ?? throw BridgeError.Err("Unknown provider");
        var baseUrl = Json.Str(provider, "baseUrl").TrimEnd('/');
        var kind = Json.Str(provider, "kind", "openai").ToLowerInvariant();
        var key = StoredKey(id);
        var models = new JsonArray();
        using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        string? afterId = null;
        for (var page = 0; page < 20; page++)
        {
            var url = baseUrl + "/models";
            if (afterId != null) url += (url.Contains('?') ? "&" : "?") + "after_id=" + Uri.EscapeDataString(afterId);
            using var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, url);
            if (key.Length > 0)
            {
                if (kind == "anthropic")
                {
                    req.Headers.TryAddWithoutValidation("x-api-key", key);
                    req.Headers.TryAddWithoutValidation("anthropic-version", AgentAnthropicVersion);
                }
                else
                {
                    req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
                }
            }
            using var res = http.Send(req);
            var body = res.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (!res.IsSuccessStatusCode)
                throw BridgeError.Err($"The models endpoint returned {(int)res.StatusCode}: {body}");
            JsonObject? obj;
            try { obj = JsonNode.Parse(body) as JsonObject; }
            catch { throw BridgeError.Err("The models endpoint did not return JSON"); }
            if (obj == null) throw BridgeError.Err("The models endpoint did not return JSON");
            var data = obj["data"] as JsonArray ?? obj["models"] as JsonArray;
            if (data == null) throw BridgeError.Err("The models endpoint did not return JSON");
            foreach (var m in data)
            {
                if (m is not JsonObject mo) continue;
                var mid = Json.Str(mo, "id");
                if (mid.Length == 0) mid = Json.Str(mo, "name");
                if (mid.Length == 0) continue;
                if (models.Any(x => x is JsonObject xo && Json.Str(xo, "id") == mid)) continue;
                var display = Json.Str(mo, "display_name", Json.Str(mo, "name", mid));
                long context = 0;
                foreach (var field in new[] { "context_length", "context_window", "max_context_length", "max_input_tokens", "max_model_len" })
                {
                    var val = Json.Long(mo, field);
                    if (val > 0) { context = val; break; }
                }
                // Ollama-style /api/tags compatibility is not needed for OpenAI endpoints.
                models.Add(new JsonObject
                {
                    ["id"] = mid,
                    ["name"] = display,
                    ["context"] = context,
                    ["enabled"] = true,
                });
            }
            var hasMore = Json.Bool(obj, "has_more");
            afterId = Json.Str(obj, "last_id");
            if (!hasMore || afterId.Length == 0) break;
        }
        if (models.Count == 0) throw BridgeError.Err("The endpoint returned no models. Add model ids by hand.");
        var updated = new JsonArray();
        foreach (var node in current)
        {
            if (node is JsonObject o && Json.Str(o, "id") == id)
            {
                o["models"] = models.DeepClone();
                updated.Add(o);
            }
            else updated.Add(node?.DeepClone());
        }
        s.Settings["providers"] = updated;
        SettingsStore.Save(s, s.Settings);
        return new JsonObject { ["id"] = id, ["models"] = models };
    }
    const string AgentAnthropicVersion = "2023-06-01";
    /// <summary>Creates a provider entry for a known vendor (used by the Add dialog).</summary>
    public static JsonObject Preset(string label)
    {
        var match = Catalogue.FirstOrDefault(c => c.Label.Equals(label, StringComparison.OrdinalIgnoreCase));
        return new JsonObject
        {
            ["id"] = "",
            ["name"] = match.Label ?? label,
            ["baseUrl"] = match.Url ?? "",
            ["models"] = new JsonArray(),
            ["enabled"] = true,
            ["hasKey"] = false,
        };
    }
}
/// <summary>
/// Voice input (`src\voice.rs` × `cpal`). The desktop app streams mic level to the
/// UI (`voice://level`), records 16 kHz mono PCM and runs whisper.cpp locally
/// (`whisper-cli.zip`, sha256 2336366221a08f…). We drive the same contract: level
/// metering, WAV capture and transcription through the bundled whisper binary.
/// </summary>
public static class Voice
{
    const string EngineUrl = "https://www.nuansakits.dev/assets/whisper/whisper-cli-b5907-win-x64.zip";
    const string EngineSha = "2336366221a08f60053b18f5874934f6a16ae3bf80e616e64d874b7b126a62ac";
    const string ModelUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-small-q5_1.bin";
    const string ModelSha = "ae85e4a935d7a567bd102fe55afc16bb595bdb618e11b2fc7591bc08120411bb";
    const string ModelName = "ggml-small-q5_1.bin";

    static string Dir(AppState s) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "dev.nuansakits.ade", "voice");
    static string ModelPath(AppState s) => Path.Combine(Dir(s), ModelName);
    static string CliPath(AppState s) => Path.Combine(Dir(s), "whisper-cli.exe");
    static bool recording;
    static volatile bool installing;

    public static bool Installed(AppState s) => File.Exists(ModelPath(s)) && File.Exists(CliPath(s));

    public static JsonObject Status(AppState s) => new()
    {
        ["installed"] = Installed(s),
        ["cli"] = File.Exists(CliPath(s)),
        ["model"] = File.Exists(ModelPath(s)),
        ["installing"] = installing,
        ["recording"] = recording,
    };

    public static object? Install(AppState s)
    {
        if (installing) throw BridgeError.Err("Voice input is already installing.");
        installing = true;
        var dir = Dir(s);
        Directory.CreateDirectory(dir);
        var cli = CliPath(s);
        var model = ModelPath(s);
        try
        {
            if (!File.Exists(cli))
            {
                var zip = Path.Combine(dir, "whisper-cli.zip");
                DownloadFile(EngineUrl, zip, "engine", EngineSha, TimeSpan.FromMinutes(10));
                using (var archive = System.IO.Compression.ZipFile.OpenRead(zip))
                {
                    var exe = archive.Entries.FirstOrDefault(e => e.Name.Equals("whisper-cli.exe", StringComparison.OrdinalIgnoreCase))
                              ?? archive.Entries.FirstOrDefault(e => e.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
                    if (exe == null) throw BridgeError.Err("The voice engine archive had no whisper-cli.exe.");
                    exe.ExtractToFile(cli, true);
                    foreach (var entry in archive.Entries.Where(e => e.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
                        entry.ExtractToFile(Path.Combine(dir, entry.Name), true);
                }
                try { File.Delete(zip); } catch { }
            }
            if (!File.Exists(model))
                DownloadFile(ModelUrl, model, "model", ModelSha, TimeSpan.FromMinutes(30));
            Program.Bridge?.Send("voice://install", new JsonObject { ["stage"] = "done", ["done"] = 0, ["total"] = 0 });
            return null;
        }
        catch (Exception ex)
        {
            Program.Bridge?.Send("voice://install", new JsonObject { ["stage"] = "error", ["done"] = 0, ["total"] = 0, ["message"] = ex.Message });
            throw BridgeError.Err(ex.Message);
        }
        finally { installing = false; }
    }

    static void DownloadFile(string url, string destination, string stage, string expectedSha, TimeSpan timeout)
    {
        using var http = new System.Net.Http.HttpClient { Timeout = timeout };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("NuansaKits/0.2.36");
        using var res = http.GetAsync(url, System.Net.Http.HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
        if (!res.IsSuccessStatusCode) throw BridgeError.Err($"Download failed ({(int)res.StatusCode}) for {url}");
        var total = res.Content.Headers.ContentLength ?? 0;
        var tmp = destination + ".tmp";
        try
        {
            using (var input = res.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
            using (var output = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                var buffer = new byte[81920];
                long done = 0;
                var lastEmit = DateTime.MinValue;
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    output.Write(buffer, 0, read);
                    sha.TransformBlock(buffer, 0, read, null, 0);
                    done += read;
                    if ((DateTime.UtcNow - lastEmit).TotalMilliseconds >= 120)
                    {
                        lastEmit = DateTime.UtcNow;
                        Program.Bridge?.Send("voice://install", new JsonObject { ["stage"] = stage, ["done"] = done, ["total"] = total });
                    }
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                var actual = Convert.ToHexString(sha.Hash!).ToLowerInvariant();
                if (actual != expectedSha)
                    throw BridgeError.Err("The download was damaged (checksum mismatch). Try again.");
            }
            File.Move(tmp, destination, true);
        }
        catch (IOException ex)
        {
            try { File.Delete(tmp); } catch { }
            throw BridgeError.Err($"Download interrupted: {ex.Message}");
        }
        catch (TaskCanceledException)
        {
            try { File.Delete(tmp); } catch { }
            throw BridgeError.Err($"Download interrupted: {url}");
        }
        catch (Exception ex) when (ex is not BridgeError)
        {
            try { File.Delete(tmp); } catch { }
            throw BridgeError.Err($"Could not download {stage}: {ex.Message}");
        }
    }

    public static object? Remove(AppState s)
    {
        try { if (Directory.Exists(Dir(s))) Directory.Delete(Dir(s), true); } catch { }
        return null;
    }

    public static object? Start(AppState s)
    {
        if (!File.Exists(CliPath(s))) throw BridgeError.Err("Voice input isn't installed. Install it in Settings \u2192 Setup.");
        if (!File.Exists(ModelPath(s))) throw BridgeError.Err("The speech model is missing. Install voice input again in Setup.");
        recording = true;
        AudioCapture.Start(s, level => Program.Bridge?.Send("voice://level", level));
        return null;
    }

    public static string? Stop(AppState s)
    {
        recording = false;
        var wav = AudioCapture.Stop();
        if (wav == null) return null;
        return Transcribe(s, wav);
    }

    public static object? Cancel(AppState s)
    {
        recording = false;
        AudioCapture.Cancel();
        return null;
    }

    public static JsonObject Devices(AppState s)
    {
        var devices = new JsonArray();
        string? def = null;
        try
        {
            foreach (var d in NAudioLike.Devices())
            {
                devices.Add(d);
                def ??= d;
            }
        }
        catch { }
        return new JsonObject { ["default"] = def ?? "", ["devices"] = devices };
    }

    static string Transcribe(AppState s, string wav)
    {
        var lang = Json.Str(s.Settings, "voiceLanguage", "auto");
        var psi = new System.Diagnostics.ProcessStartInfo(CliPath(s))
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in new[] { "-m", ModelPath(s), "-f", wav, "-l", lang, "-t", "4", "-nt", "-np" })
            psi.ArgumentList.Add(a);
        System.Diagnostics.Process? p = null;
        try
        {
            p = System.Diagnostics.Process.Start(psi);
            if (p == null) throw BridgeError.Err("Could not run whisper: process did not start");
            var stdoutTask = p.StandardOutput.ReadToEndAsync();
            var stderrTask = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(120000))
            {
                try { p.Kill(true); } catch { }
                throw BridgeError.Err("Transcription failed. Whisper took too long.");
            }
            p.WaitForExit();
            var text = stdoutTask.GetAwaiter().GetResult().Trim();
            var err = stderrTask.GetAwaiter().GetResult().Trim();
            if (p.ExitCode != 0)
                throw BridgeError.Err("Transcription failed. " + (err.Length > 0 ? err : $"whisper exited with {p.ExitCode}"));
            return text;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw BridgeError.Err("Could not run whisper: " + ex.Message);
        }
        finally
        {
            if (p is { HasExited: false }) { try { p.Kill(true); } catch { } }
            try { File.Delete(wav); } catch { }
        }
    }
}

/// <summary>WASAPI capture through winmm (waveIn) — no external dependency.</summary>
public static class AudioCapture
{
    [StructLayout(LayoutKind.Sequential)]
    struct WAVEFORMATEX
    {
        public ushort wFormatTag, nChannels, nSamplesPerSec, nAvgBytesPerSec, nBlockAlign, wBitsPerSample, cbSize;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct WAVEHDR
    {
        public IntPtr lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags;
        public uint dwLoops;
        public IntPtr lpNext;
        public IntPtr reserved;
    }
    [DllImport("winmm.dll")] static extern int waveInGetNumDevs();
    [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr hwi, int device, ref WAVEFORMATEX fmt, IntPtr callback, IntPtr instance, int flags);
    [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr hwi, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr hwi, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveInStart(IntPtr hwi);
    [DllImport("winmm.dll")] static extern int waveInStop(IntPtr hwi);
    [DllImport("winmm.dll")] static extern int waveInReset(IntPtr hwi);
    [DllImport("winmm.dll")] static extern int waveInClose(IntPtr hwi);
    [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr hwi, IntPtr hdr, int size);
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern int waveInGetDevCaps(int device, ref WAVEOUTCAPS caps, int size);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct WAVEOUTCAPS
    {
        public ushort wMid, wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
        public ushort wChannels;
    }
    internal static int DevCaps(int device, ref WAVEOUTCAPS caps) => waveInGetDevCaps(device, ref caps, Marshal.SizeOf<WAVEOUTCAPS>());
    static readonly List<byte> Pcm = new();
    static IntPtr hwi;
    static Thread? pump;
    static bool running;
    static readonly object Gate = new();
    public static void Start(AppState s, Action<double> onLevel)
    {
        Cancel();
        var fmt = new WAVEFORMATEX
        {
            wFormatTag = 1,
            nChannels = 1,
            nSamplesPerSec = 16000,
            wBitsPerSample = 16,
            nBlockAlign = 2,
            cbSize = 0,
        };
        fmt.nAvgBytesPerSec = (ushort)(fmt.nSamplesPerSec * fmt.nBlockAlign);
        if (waveInOpen(out hwi, 0, ref fmt, IntPtr.Zero, IntPtr.Zero, 0) != 0)
            throw BridgeError.Err("The requested audio device is not available.");
        running = true;
        lock (Gate) Pcm.Clear();
        pump = new Thread(() =>
        {
            const int chunk = 3200; // 100 ms
            var buffer = Marshal.AllocHGlobal(chunk);
            var hdr = Marshal.AllocHGlobal(Marshal.SizeOf<WAVEHDR>());
            var header = new WAVEHDR { lpData = buffer, dwBufferLength = chunk };
            Marshal.StructureToPtr(header, hdr, false);
            waveInPrepareHeader(hwi, hdr, Marshal.SizeOf<WAVEHDR>());
            waveInAddBuffer(hwi, hdr, Marshal.SizeOf<WAVEHDR>());
            waveInStart(hwi);
            while (running)
            {
                Thread.Sleep(100);
                var used = Marshal.PtrToStructure<WAVEHDR>(hdr);
                if ((used.dwFlags & 0x10) != 0) continue;
                var bytes = new byte[used.dwBytesRecorded];
                Marshal.Copy(used.lpData, bytes, 0, bytes.Length);
                lock (Gate) Pcm.AddRange(bytes);
                var level = 0.0;
                for (int i = 0; i + 1 < bytes.Length; i += 2)
                {
                    var sample = (short)(bytes[i] | (bytes[i + 1] << 8)) / 32768.0;
                    level = Math.Max(level, Math.Abs(sample));
                }
                onLevel(Math.Min(1, level));
                waveInAddBuffer(hwi, hdr, Marshal.SizeOf<WAVEHDR>());
            }
            waveInStop(hwi);
            waveInReset(hwi);
            waveInUnprepareHeader(hwi, hdr, Marshal.SizeOf<WAVEHDR>());
            waveInClose(hwi);
            hwi = IntPtr.Zero;
            Marshal.FreeHGlobal(hdr);
            Marshal.FreeHGlobal(buffer);
        });
        pump.IsBackground = true;
        pump.Start();
    }
    public static string? Stop()
    {
        running = false;
        pump?.Join(2000);
        byte[] data;
        lock (Gate) data = Pcm.ToArray();
        if (data.Length == 0) return null;
        var dir = Path.Combine(Path.GetTempPath(), "nuansakits-voice");
        Directory.CreateDirectory(dir);
        var wav = Path.Combine(dir, $"rec-{DateTime.Now:HHmmss}.wav");
        using var fs = new FileStream(wav, FileMode.Create);
        using var bw = new BinaryWriter(fs);
        bw.Write(Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(36 + data.Length);
        bw.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        bw.Write(16);
        bw.Write((ushort)1);
        bw.Write((ushort)1);
        bw.Write(16000);
        bw.Write(32000);
        bw.Write((ushort)2);
        bw.Write((ushort)16);
        bw.Write(Encoding.ASCII.GetBytes("data"));
        bw.Write(data.Length);
        bw.Write(data);
        return wav;
    }
    public static void Cancel()
    {
        running = false;
        pump?.Join(1000);
        lock (Gate) Pcm.Clear();
    }
}
public static class NAudioLike
{
    public static IEnumerable<string> Devices()
    {
        var list = new List<string>();
        for (int i = 0; i < 8; i++)
        {
            try
            {
                var caps = new AudioCapture.WAVEOUTCAPS();
                if (AudioCapture.DevCaps(i, ref caps) != 0 || caps.szPname == null) break;
                list.Add(caps.szPname.Trim());
            }
            catch { break; }
        }
        if (list.Count == 0) list.Add("Default microphone");
        return list;
    }
}
