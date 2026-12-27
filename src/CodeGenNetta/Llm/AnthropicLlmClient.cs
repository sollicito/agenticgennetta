using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CodeGenNetta.Security;

namespace CodeGenNetta.Llm;

/// <summary>
/// Native REST client for the Anthropic Messages API (Claude models).
/// Supports system instructions, structured tool calling (tool_use / tool_result),
/// token usage reporting, and exponential-backoff retry on HTTP 429 / 5xx.
/// </summary>
public sealed class AnthropicLlmClient : ILlmClient
{
    public const string DefaultApiVersion = "2023-06-01";
    private readonly HttpClient _http;
    private readonly string _apiKey;
    private readonly string _baseUrl;
    private readonly int _maxRetries;

    public AnthropicLlmClient(
        HttpClient httpClient,
        string apiKey,
        string model = "claude-sonnet-4-6",
        string baseUrl = "https://api.anthropic.com",
        int maxRetries = 3)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new ArgumentException("ANTHROPIC_API_KEY is required.", nameof(apiKey));

        _http = httpClient;
        _apiKey = apiKey;
        ModelName = model;
        _baseUrl = baseUrl.TrimEnd('/');
        _maxRetries = Math.Max(0, maxRetries);
    }

    public string ProviderName => "anthropic";
    public string ModelName { get; }

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct = default)
    {
        string url = $"{_baseUrl}/v1/messages";
        JsonObject payload = BuildPayload(request);
        string body = payload.ToJsonString();

        string responseBody = await SendWithRetryAsync(url, body, ct);
        return ParseResponse(responseBody);
    }

    internal JsonObject BuildPayload(LlmRequest request)
    {
        var messages = new JsonArray();
        for (int i = 0; i < request.Messages.Count; i++)
        {
            ChatMessage msg = request.Messages[i];
            if (msg.Role == MessageRole.System) continue;

            if (msg.Role == MessageRole.Tool)
            {
                var blocks = new JsonArray();
                while (i < request.Messages.Count && request.Messages[i].Role == MessageRole.Tool)
                {
                    ChatMessage toolMsg = request.Messages[i];
                    blocks.Add(new JsonObject
                    {
                        ["type"] = "tool_result",
                        ["tool_use_id"] = toolMsg.ToolCallId ?? "unknown",
                        ["content"] = toolMsg.Content
                    });
                    i++;
                }
                i--;
                messages.Add(new JsonObject { ["role"] = "user", ["content"] = blocks });
                continue;
            }

            if (msg.Role == MessageRole.Assistant)
            {
                var blocks = new JsonArray();
                if (!string.IsNullOrEmpty(msg.Content))
                {
                    blocks.Add(new JsonObject { ["type"] = "text", ["text"] = msg.Content });
                }
                foreach (ToolCall tc in msg.ToolCalls)
                {
                    JsonNode inputNode = string.IsNullOrWhiteSpace(tc.ArgumentsJson)
                        ? new JsonObject()
                        : JsonNode.Parse(tc.ArgumentsJson) ?? new JsonObject();
                    blocks.Add(new JsonObject
                    {
                        ["type"] = "tool_use",
                        ["id"] = tc.Id,
                        ["name"] = tc.Name,
                        ["input"] = inputNode
                    });
                }
                if (blocks.Count > 0)
                {
                    messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = blocks });
                }
                continue;
            }

            messages.Add(new JsonObject { ["role"] = "user", ["content"] = msg.Content });
        }

        var root = new JsonObject
        {
            ["model"] = ModelName,
            ["max_tokens"] = request.MaxOutputTokens ?? 4096,
            ["temperature"] = request.Temperature,
            ["messages"] = messages
        };

        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            root["system"] = request.SystemPrompt;
        }

        if (request.Tools.Count > 0)
        {
            var tools = new JsonArray();
            foreach (ToolDefinition tool in request.Tools)
            {
                tools.Add(new JsonObject
                {
                    ["name"] = tool.Name,
                    ["description"] = tool.Description,
                    ["input_schema"] = JsonNode.Parse(tool.ParametersSchema.GetRawText()) ?? new JsonObject { ["type"] = "object" }
                });
            }
            root["tools"] = tools;
        }

        return root;
    }

    internal LlmResponse ParseResponse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        var text = new StringBuilder();
        var toolCalls = new List<ToolCall>();
        string finishReason = root.TryGetProperty("stop_reason", out JsonElement sr) && sr.ValueKind == JsonValueKind.String
            ? sr.GetString() ?? "end_turn"
            : "end_turn";

        if (root.TryGetProperty("content", out JsonElement content) && content.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement block in content.EnumerateArray())
            {
                string type = block.TryGetProperty("type", out JsonElement t) && t.ValueKind == JsonValueKind.String
                    ? t.GetString() ?? string.Empty
                    : string.Empty;

                if (type == "text" && block.TryGetProperty("text", out JsonElement txt) && txt.ValueKind == JsonValueKind.String)
                {
                    if (text.Length > 0) text.AppendLine();
                    text.Append(txt.GetString());
                }
                else if (type == "tool_use")
                {
                    string id = block.TryGetProperty("id", out JsonElement idEl) ? idEl.GetString() ?? Guid.NewGuid().ToString("N") : Guid.NewGuid().ToString("N");
                    string name = block.GetProperty("name").GetString() ?? string.Empty;
                    string argsJson = block.TryGetProperty("input", out JsonElement inp) ? inp.GetRawText() : "{}";
                    toolCalls.Add(new ToolCall(id, name, argsJson));
                }
            }
        }

        int inTok = 0;
        int outTok = 0;
        if (root.TryGetProperty("usage", out JsonElement usage))
        {
            if (usage.TryGetProperty("input_tokens", out JsonElement p) && p.TryGetInt32(out int pv)) inTok = pv;
            if (usage.TryGetProperty("output_tokens", out JsonElement c) && c.TryGetInt32(out int cv)) outTok = cv;
        }

        string respModel = root.TryGetProperty("model", out JsonElement m) && m.ValueKind == JsonValueKind.String
            ? m.GetString() ?? ModelName
            : ModelName;

        return new LlmResponse(text.ToString(), toolCalls, new TokenUsage(inTok, outTok), finishReason, ProviderName, respModel);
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
                httpReq.Headers.Add("x-api-key", _apiKey);
                httpReq.Headers.Add("anthropic-version", DefaultApiVersion);

                using HttpResponseMessage resp = await _http.SendAsync(httpReq, ct);
                string respText = await resp.Content.ReadAsStringAsync(ct);
                if (resp.IsSuccessStatusCode)
                {
                    return respText;
                }

                bool retryable = resp.StatusCode == HttpStatusCode.TooManyRequests || (int)resp.StatusCode >= 500;
                if (!retryable || attempt == _maxRetries)
                {
                    throw new HttpRequestException($"Anthropic API error {(int)resp.StatusCode}: {SecretRedactor.Redact(Truncate(respText, 600))}");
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

        throw last ?? new InvalidOperationException("Anthropic API request failed after retries.");
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "...";
}
