using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;

namespace NkHost;

/// <summary>
/// Direct API providers (`settings.agent == "api"`) and the built-in Nuansa Router
/// (`settings.agent == "nuansa"`, base `https://www.nuansakits.dev/api/router/v1`,
/// Bearer account token). Speaks OpenAI-compatible `/chat/completions` SSE and
/// Anthropic-compatible `/messages` SSE, re-emitting deltas in ACP vocabulary
/// (`agent_thought_chunk`, `agent_message_chunk`, `tool_call`, `usage_update`).
/// Field names recovered from the binary: `stream_options`, `reasoning_effort`,
/// `choices`, `tool_calls`, `prompt_tokens`, `completion_tokens`, `finish_reason`,
/// `function.arguments`, `max_tokens`, `delta`, `reasoning_content`.
/// </summary>
public static class ApiAgent
{
    static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
    static readonly Dictionary<string, string> SessionModels = new();
    static readonly Dictionary<string, string> SessionEffort = new();

    public static readonly string[] DefaultModels =
    {
        "claude-sonnet-4-5", "claude-opus-4-1", "gpt-5", "gpt-4.1", "gpt-4o",
        "gemini-3.8-flash", "deepseek-chat", "deepseek-reasoner", "kimi-k2-0905",
        "qwen3-coder", "grok-4", "llama-4-maverick", "mistral-large-latest",
    };

    public static void SetSessionModel(string sessionId, string modelId)
    {
        if (sessionId.Length > 0 && modelId.Length > 0) SessionModels[sessionId] = modelId;
    }

    public static string SessionModel(string sessionId) =>
        sessionId.Length > 0 && SessionModels.TryGetValue(sessionId, out var model) ? model : "";

    public static void SetEffort(string sessionId, string effort)
    {
        if (sessionId.Length > 0 && effort.Length > 0) SessionEffort[sessionId] = effort;
    }

    static string EffortFor(string sessionId) =>
        sessionId.Length > 0 && SessionEffort.TryGetValue(sessionId, out var e) ? e : "medium";

    sealed class Provider
    {
        public string Id = "";
        public string Label = "";
        public string BaseUrl = "";
        public string Model = "";
        public string Kind = "openai";
        public string? Key;
        public List<string> Models = new();
    }

    static Provider? Resolve(AppState s, string? wantedId = null)
    {
        if (Json.Str(s.Settings, "agent") == "nuansa")
        {
            var token = Account.Token(s) ?? throw BridgeError.Err("Sign in to NuansaKits to use Nuansa Router.");
            var model = Json.Str(s.Settings, "apiModel");
            if (model.Length == 0) model = DefaultModels[0];
            return new Provider
            {
                Id = "nuansa",
                Label = "Nuansa Router",
                BaseUrl = "https://www.nuansakits.dev/api/router/v1",
                Model = model,
                Key = token,
                Models = DefaultModels.ToList(),
            };
        }
        var providers = (s.Settings["providers"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().ToList();
        if (providers.Count == 0) return null;
        var provider = providers.FirstOrDefault(p => Json.Str(p, "id") == wantedId)
                       ?? providers.FirstOrDefault(p => Json.Bool(p, "enabled", true))
                       ?? providers[0];
        var models = (provider["models"] as JsonArray ?? new JsonArray())
            .OfType<JsonObject>()
            .Where(m => Json.Bool(m, "enabled", true))
            .Select(m => Json.Str(m, "id"))
            .ToList();
        var apiModel = Json.Str(s.Settings, "apiModel");
        if (apiModel.Length > 0 && !models.Contains(apiModel)) models.Insert(0, apiModel);
        return new Provider
        {
            Id = Json.Str(provider, "id"),
            Label = Json.Str(provider, "name", "API"),
            BaseUrl = Json.Str(provider, "baseUrl"),
            Model = apiModel.Length > 0 ? apiModel : models.FirstOrDefault() ?? "",
            Kind = Json.Str(provider, "kind", "openai").ToLowerInvariant(),
            Key = Providers.StoredKey(Json.Str(provider, "id")) is { Length: > 0 } storedKey ? storedKey : null,
            Models = models,
        };
    }

    static void EmitChunk(TauriBridge bridge, string sessionId, string kind, string text)
    {
        bridge.Send("agent://update", new JsonObject
        {
            ["sessionId"] = sessionId,
            ["update"] = new JsonObject
            {
                ["sessionUpdate"] = kind,
                ["content"] = new JsonObject { ["type"] = "text", ["text"] = text },
            },
        });
    }

    static string FriendlyHttpError(int status, string label, string body)
    {
        var detail = body.Length > 400 ? body[..400] : body;
        return status switch
        {
            401 => $"{label} didn't accept the sign-in or API key (error 401). Check the key in Settings \u2192 Agent, then press Retry.",
            402 => $"{label} says the account is out of credit or needs payment (error 402).",
            403 => $"{label} doesn't allow this key or model (error 403). Check the key's permissions or pick another model.",
            404 => $"{label} doesn't know this model or address (error 404). Check the base URL and the model in the picker.",
            408 => $"{label} gave up waiting for the request (error 408). Press Retry.",
            413 => $"This message is too big for {label} (error 413): too many images or a very long chat. Remove attachments or compact the chat, then press Retry.",
            429 => $"{label} is getting too many requests right now, or the quota ran out (error 429). Wait a minute, then press Retry.",
            500 or 502 or 503 => $"{label} is temporarily unavailable (error {status}): the AI server behind it didn't answer in time or is overloaded. This usually passes within a minute. Press Retry, or switch models.",
            _ => $"The AI provider {label} answered with error {status}. Press Retry. It said: \"{detail}\"",
        };
    }

    public static object? Prompt(AppState s, JsonObject args, TauriBridge bridge)
    {
        var provider = Resolve(s) ?? throw BridgeError.Err("No model is enabled. Fetch models for a provider in Settings \u2192 Agent.");
        if (provider.Model.Length == 0) throw BridgeError.Err("No model is enabled. Fetch models for a provider in Settings \u2192 Agent.");
        var sessionId = Json.Str(args, "sessionId");
        if (sessionId.Length == 0) sessionId = Guid.NewGuid().ToString();
        var picked = SessionModel(sessionId);
        if (picked.Length > 0) provider.Model = picked;

        var text = Json.Str(args, "text");
        var skillsArr = Json.Arr(args, "skills");
        var imagesArr = Json.Arr(args, "images");
        var filesArr = Json.Arr(args, "files");
        var prefix = PromptComposer.AttachmentPrefix(s, skillsArr, imagesArr, filesArr);
        var userText = prefix.Length > 0 ? prefix + text : text;
        if (Json.Bool(args, "recall"))
        {
            var reload = "- Read the compaction summary above\n- Read this thread's memory file and the memory files of the recent chats listed in <nuansakits_memory> that relate to the current work";
            if (Json.Bool(s.Settings, "obsidianEnabled")) reload += "\n- Read Index.md in the Obsidian vault, then the notes for this place and for the work in progress (search the vault for it)";
            userText = "NuansaKits just compacted this chat: older turns are now a summary, so details may be missing. Before anything else, reload what you need to keep working:\n" + reload +
                "\n\nThen reply with a short recap in the user's language: what this chat is working on, what is done, the decisions and conventions to keep, and the next step. In this turn only read: don't change the Studio place, start a playtest or write notes.\n\n" + userText;
        }
        var system = PromptComposer.Compose(s, "", skillsArr, null,
            Json.Bool(args, "verify"), Json.Str(args, "studioName"),
            Json.Str(args, "recap"), Json.Str(args, "studioId"));
        var messages = new JsonArray();
        foreach (var h in ThreadHistory(s, Json.Str(args, "threadId"))) messages.Add(h);
        messages.Add(new JsonObject { ["role"] = "user", ["content"] = userText });

        var isAnthropic = provider.Kind == "anthropic" || provider.BaseUrl.Contains("anthropic.com", StringComparison.OrdinalIgnoreCase);
        var url = provider.BaseUrl.TrimEnd('/') + (isAnthropic ? "/messages" : "/chat/completions");

        HttpRequestMessage BuildRequest()
        {
            JsonObject body;
            if (isAnthropic)
            {
                body = new JsonObject
                {
                    ["model"] = provider.Model,
                    ["system"] = system,
                    ["messages"] = messages.DeepClone(),
                    ["stream"] = true,
                    ["max_tokens"] = 8192,
                };
            }
            else
            {
                var withSystem = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = system } };
                foreach (var m in messages) withSystem.Add(m?.DeepClone());
                body = new JsonObject
                {
                    ["model"] = provider.Model,
                    ["messages"] = withSystem,
                    ["stream"] = true,
                    ["stream_options"] = new JsonObject { ["include_usage"] = true },
                    ["max_tokens"] = 8192,
                };
                var effort = EffortFor(sessionId);
                if (effort.Length > 0) body["reasoning_effort"] = effort;
            }
            var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
            };
            if (provider.Key != null)
            {
                if (isAnthropic)
                {
                    req.Headers.TryAddWithoutValidation("x-api-key", provider.Key);
                    req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
                }
                else
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", provider.Key);
                }
            }
            req.Headers.UserAgent.ParseAdd("NuansaKits/0.2.36");
            return req;
        }

        try
        {
            using var request = BuildRequest();
            using var res = Http.Send(request, HttpCompletionOption.ResponseHeadersRead);
            if (!res.IsSuccessStatusCode)
            {
                var err = res.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                throw BridgeError.Err(FriendlyHttpError((int)res.StatusCode, provider.Label, err));
            }
            using var stream = res.Content.ReadAsStream();
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var accumulated = new StringBuilder();
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
                var payload = line[5..].Trim();
                if (payload == "[DONE]") break;
                JsonObject? chunk;
                try { chunk = JsonNode.Parse(payload) as JsonObject; }
                catch { throw BridgeError.Err("Bad stream data: " + payload); }
                if (chunk == null) continue;

                if (isAnthropic)
                {
                    var type = Json.Str(chunk, "type");
                    if (type == "message_start" && chunk["message"]?["usage"] is JsonObject mu)
                    {
                        bridge.Send("agent://update", new JsonObject
                        {
                            ["sessionId"] = sessionId,
                            ["update"] = new JsonObject
                            {
                                ["sessionUpdate"] = "usage_update",
                                ["used"] = Json.Long(mu, "input_tokens") + Json.Long(mu, "output_tokens"),
                                ["size"] = 0,
                            },
                        });
                    }
                    if (type == "content_block_delta" && chunk["delta"] is JsonObject d0)
                    {
                        var thinking = Json.Str(d0, "thinking");
                        if (thinking.Length > 0) EmitChunk(bridge, sessionId, "agent_thought_chunk", thinking);
                        var t = Json.Str(d0, "text");
                        if (t.Length > 0)
                        {
                            accumulated.Append(t);
                            EmitChunk(bridge, sessionId, "agent_message_chunk", t);
                        }
                    }
                    continue;
                }

                if (chunk["usage"] is JsonObject usage)
                {
                    bridge.Send("agent://update", new JsonObject
                    {
                        ["sessionId"] = sessionId,
                        ["update"] = new JsonObject
                        {
                            ["sessionUpdate"] = "usage_update",
                            ["used"] = Json.Long(usage, "prompt_tokens") + Json.Long(usage, "completion_tokens"),
                            ["size"] = 0,
                        },
                    });
                }
                if (chunk["choices"] is not JsonArray choices || choices.Count == 0) continue;
                if (choices[0] is not JsonObject choice) continue;
                if (choice["delta"] is not JsonObject delta) continue;
                var reasoning = Json.Str(delta, "reasoning_content");
                if (reasoning.Length == 0) reasoning = Json.Str(delta, "reasoning");
                if (reasoning.Length > 0) EmitChunk(bridge, sessionId, "agent_thought_chunk", reasoning);
                var content = Json.Str(delta, "content");
                if (content.Length > 0)
                {
                    accumulated.Append(content);
                    EmitChunk(bridge, sessionId, "agent_message_chunk", content);
                }
                if (delta["tool_calls"] is JsonArray toolCalls)
                {
                    foreach (var node in toolCalls)
                    {
                        if (node is not JsonObject call) continue;
                        var fn = call["function"] as JsonObject;
                        bridge.Send("agent://update", new JsonObject
                        {
                            ["sessionId"] = sessionId,
                            ["update"] = new JsonObject
                            {
                                ["sessionUpdate"] = "tool_call",
                                ["toolCallId"] = Json.Str(call, "id"),
                                ["title"] = Json.Str(fn ?? new JsonObject(), "name"),
                                ["status"] = "pending",
                            },
                        });
                    }
                }
            }
            return new JsonObject { ["sessionId"] = sessionId, ["stopReason"] = "end_turn", ["text"] = accumulated.ToString() };
        }
        catch (HttpRequestException ex)
        {
            throw BridgeError.Err($"Couldn't connect to {provider.Label}. Check your internet connection (or VPN/proxy), then press Retry. {ex.Message}");
        }
    }

    /// <summary>One-shot, non-streaming completion (used by `improve_prompt`).</summary>
    public static string? Complete(AppState s, string prompt)
    {
        Provider? provider;
        try { provider = Resolve(s); } catch { return null; }
        if (provider == null || provider.Model.Length == 0) return null;
        var isAnthropic = provider.Kind == "anthropic" || provider.BaseUrl.Contains("anthropic.com", StringComparison.OrdinalIgnoreCase);
        var body = new JsonObject
        {
            ["model"] = provider.Model,
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "user", ["content"] = prompt },
            },
            ["max_tokens"] = 2000,
        };
        var request = new HttpRequestMessage(HttpMethod.Post, provider.BaseUrl.TrimEnd('/') + (isAnthropic ? "/messages" : "/chat/completions"))
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        if (provider.Key != null)
        {
            if (isAnthropic)
            {
                request.Headers.TryAddWithoutValidation("x-api-key", provider.Key);
                request.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
            }
            else
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", provider.Key);
            }
        }
        using var res = Http.Send(request);
        if (!res.IsSuccessStatusCode) return null;
        var text = res.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        var obj = JsonNode.Parse(text) as JsonObject;
        if (obj == null) return null;
        if (isAnthropic && obj["content"] is JsonArray blocks)
        {
            var sb = new StringBuilder();
            foreach (var b in blocks.OfType<JsonObject>())
                sb.Append(Json.Str(b, "text"));
            return sb.ToString();
        }
        return obj["choices"] is JsonArray a && a.Count > 0 && a[0] is JsonObject c
            ? Json.Str(c["message"] as JsonObject ?? new JsonObject(), "content")
            : null;
    }

    static IEnumerable<JsonObject> ThreadHistory(AppState s, string threadId)
    {
        if (threadId.Length == 0 || !Json.Bool(s.Settings, "threadMemory", true)) yield break;
        var path = Path.Combine(s.SettingsDir, "threads", threadId + ".json");
        if (!File.Exists(path)) yield break;
        JsonObject? thread;
        try { thread = JsonNode.Parse(File.ReadAllText(path)) as JsonObject; }
        catch { yield break; }
        if (thread?["items"] is not JsonArray items) yield break;
        foreach (var item in items)
        {
            if (item is not JsonObject io) continue;
            var type = Json.Str(io, "type");
            var role = type switch
            {
                "user" => "user",
                "agent" => "assistant",
                _ => null,
            };
            if (role == null) continue;
            var content = Json.Str(io, "text");
            if (content.Length == 0) continue;
            yield return new JsonObject { ["role"] = role, ["content"] = content };
        }
    }
}
