using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CodeGenNetta.Security;

namespace CodeGenNetta.Llm;

public sealed class OpenAiCompatibleLlmClient : ILlmClient
{
    private readonly HttpClient _http;
    private readonly string _apiKey;
    private readonly string _baseUrl;
    private readonly int _maxRetries;

    public OpenAiCompatibleLlmClient(
        HttpClient httpClient,
        string apiKey,
        string model = "gpt-4o-mini",
        string baseUrl = "https://api.openai.com/v1",
        int maxRetries = 3)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new ArgumentException("OPENAI_API_KEY is required.", nameof(apiKey));

        _http = httpClient;
        _apiKey = apiKey;
        ModelName = model;
        _baseUrl = baseUrl.TrimEnd('/');
        _maxRetries = Math.Max(0, maxRetries);
    }

    public string ProviderName => "openai";
    public string ModelName { get; }

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct = default)
    {
        string url = $"{_baseUrl}/chat/completions";
        JsonObject payload = BuildPayload(request);
        string body = payload.ToJsonString();

        string responseBody = await SendWithRetryAsync(url, body, ct);
        return ParseResponse(responseBody);
    }

    internal JsonObject BuildPayload(LlmRequest request)
    {
        var messages = new JsonArray();
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            messages.Add(new JsonObject { ["role"] = "system", ["content"] = request.SystemPrompt });
        }

        foreach (ChatMessage msg in request.Messages)
        {
            switch (msg.Role)
            {
                case MessageRole.System:
                    messages.Add(new JsonObject { ["role"] = "system", ["content"] = msg.Content });
                    break;
                case MessageRole.User:
                    messages.Add(new JsonObject { ["role"] = "user", ["content"] = msg.Content });
                    break;
                case MessageRole.Assistant:
                    var assistant = new JsonObject
                    {
                        ["role"] = "assistant",
                        ["content"] = string.IsNullOrEmpty(msg.Content) && msg.ToolCalls.Count > 0 ? null : msg.Content
                    };
                    if (msg.ToolCalls.Count > 0)
                    {
                        var calls = new JsonArray();
                        foreach (ToolCall tc in msg.ToolCalls)
                        {
                            calls.Add(new JsonObject
                            {
                                ["id"] = tc.Id,
                                ["type"] = "function",
                                ["function"] = new JsonObject
                                {
                                    ["name"] = tc.Name,
                                    ["arguments"] = string.IsNullOrWhiteSpace(tc.ArgumentsJson) ? "{}" : tc.ArgumentsJson
                                }
                            });
                        }
                        assistant["tool_calls"] = calls;
                    }
                    messages.Add(assistant);
                    break;
                case MessageRole.Tool:
                    messages.Add(new JsonObject
                    {
                        ["role"] = "tool",
                        ["tool_call_id"] = msg.ToolCallId ?? "unknown",
                        ["content"] = msg.Content
                    });
                    break;
            }
        }

        var root = new JsonObject
        {
            ["model"] = ModelName,
            ["temperature"] = request.Temperature,
            ["messages"] = messages
        };

        if (request.MaxOutputTokens is int maxOut)
        {
            root["max_tokens"] = maxOut;
        }

        if (request.Tools.Count > 0)
        {
            var tools = new JsonArray();
            foreach (ToolDefinition tool in request.Tools)
            {
                tools.Add(new JsonObject
                {
                    ["type"] = "function",
                    ["function"] = new JsonObject
                    {
                        ["name"] = tool.Name,
                        ["description"] = tool.Description,
                        ["parameters"] = JsonNode.Parse(tool.ParametersSchema.GetRawText()) ?? new JsonObject { ["type"] = "object" }
                    }
                });
            }
            root["tools"] = tools;
            root["tool_choice"] = "auto";
        }

        return root;
    }

    internal LlmResponse ParseResponse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        string content = string.Empty;
        string finishReason = "stop";
        var toolCalls = new List<ToolCall>();

        if (root.TryGetProperty("choices", out JsonElement choices) && choices.GetArrayLength() > 0)
        {
            JsonElement first = choices[0];
            if (first.TryGetProperty("finish_reason", out JsonElement fr) && fr.ValueKind == JsonValueKind.String)
            {
                finishReason = fr.GetString() ?? "stop";
            }

            if (first.TryGetProperty("message", out JsonElement msg))
            {
                if (msg.TryGetProperty("content", out JsonElement c) && c.ValueKind == JsonValueKind.String)
                {
                    content = c.GetString() ?? string.Empty;
                }

                if (msg.TryGetProperty("tool_calls", out JsonElement calls) && calls.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement tc in calls.EnumerateArray())
                    {
                        string id = tc.TryGetProperty("id", out JsonElement idEl) ? idEl.GetString() ?? Guid.NewGuid().ToString("N") : Guid.NewGuid().ToString("N");
                        JsonElement fn = tc.GetProperty("function");
                        string name = fn.GetProperty("name").GetString() ?? string.Empty;
                        string args = fn.TryGetProperty("arguments", out JsonElement a) ? a.GetString() ?? "{}" : "{}";
                        toolCalls.Add(new ToolCall(id, name, args));
                    }
                }
            }
        }

        int inTok = 0;
        int outTok = 0;
        if (root.TryGetProperty("usage", out JsonElement usage))
        {
            if (usage.TryGetProperty("prompt_tokens", out JsonElement p) && p.TryGetInt32(out int pv)) inTok = pv;
            if (usage.TryGetProperty("completion_tokens", out JsonElement c) && c.TryGetInt32(out int cv)) outTok = cv;
        }

        return new LlmResponse(content, toolCalls, new TokenUsage(inTok, outTok), finishReason, ProviderName, ModelName);
    }

    private async Task<string> SendWithRetryAsync(string url, string body, CancellationToken ct)
    {
        Exception? last = null;
        for (int attempt = 0; attempt <= _maxRetries; attempt++)
        {
            try
            {
                using var httpReq = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                };
                httpReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);

                using HttpResponseMessage resp = await _http.SendAsync(httpReq, ct);
                string respText = await resp.Content.ReadAsStringAsync(ct);
                if (resp.IsSuccessStatusCode)
                {
                    return respText;
                }

                bool retryable = resp.StatusCode == HttpStatusCode.TooManyRequests || (int)resp.StatusCode >= 500;
                if (!retryable || attempt == _maxRetries)
                {
                    throw new HttpRequestException($"OpenAI-compatible API error {(int)resp.StatusCode}: {SecretRedactor.Redact(Truncate(respText, 600))}");
                }

                TimeSpan delay = resp.Headers.RetryAfter?.Delta ?? TimeSpan.FromMilliseconds(400 * Math.Pow(2, attempt));
                await Task.Delay(delay, ct);
            }
            catch (Exception ex) when (attempt < _maxRetries && !ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException)
            {
                last = ex;
                await Task.Delay(TimeSpan.FromMilliseconds(400 * Math.Pow(2, attempt)), ct);
            }
        }

        throw last ?? new InvalidOperationException("OpenAI-compatible API request failed after retries.");
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "...";
}
