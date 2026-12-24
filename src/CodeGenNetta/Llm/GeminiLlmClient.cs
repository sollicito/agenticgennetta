using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CodeGenNetta.Security;

namespace CodeGenNetta.Llm;

public sealed class GeminiLlmClient : ILlmClient
{
    private readonly HttpClient _http;
    private readonly string _apiKey;
    private readonly string _baseUrl;
    private readonly int _maxRetries;

    public GeminiLlmClient(
        HttpClient httpClient,
        string apiKey,
        string model = "gemini-2.5-flash",
        string baseUrl = "https://generativelanguage.googleapis.com/v1beta",
        int maxRetries = 3)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new ArgumentException("GEMINI_API_KEY is required.", nameof(apiKey));

        _http = httpClient;
        _apiKey = apiKey;
        ModelName = model;
        _baseUrl = baseUrl.TrimEnd('/');
        _maxRetries = Math.Max(0, maxRetries);
    }

    public string ProviderName => "gemini";
    public string ModelName { get; }

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct = default)
    {
        string url = $"{_baseUrl}/models/{Uri.EscapeDataString(ModelName)}:generateContent";
        JsonObject payload = BuildPayload(request);
        string body = payload.ToJsonString();

        string responseBody = await SendWithRetryAsync(url, body, ct);
        return ParseResponse(responseBody);
    }

    internal JsonObject BuildPayload(LlmRequest request)
    {
        var root = new JsonObject
        {
            ["generationConfig"] = new JsonObject
            {
                ["temperature"] = request.Temperature
            }
        };

        if (request.MaxOutputTokens is int maxOut)
        {
            root["generationConfig"]!["maxOutputTokens"] = maxOut;
        }

        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            root["systemInstruction"] = new JsonObject
            {
                ["parts"] = new JsonArray { new JsonObject { ["text"] = request.SystemPrompt } }
            };
        }

        var contents = new JsonArray();
        for (int i = 0; i < request.Messages.Count; i++)
        {
            ChatMessage msg = request.Messages[i];
            if (msg.Role == MessageRole.System) continue;

            if (msg.Role == MessageRole.Tool)
            {
                // Merge consecutive tool responses into a single 'user' turn with multiple functionResponse parts
                var parts = new JsonArray();
                while (i < request.Messages.Count && request.Messages[i].Role == MessageRole.Tool)
                {
                    ChatMessage toolMsg = request.Messages[i];
                    parts.Add(new JsonObject
                    {
                        ["functionResponse"] = new JsonObject
                        {
                            ["name"] = toolMsg.ToolName ?? "tool",
                            ["response"] = new JsonObject { ["result"] = toolMsg.Content }
                        }
                    });
                    i++;
                }
                i--;
                contents.Add(new JsonObject { ["role"] = "user", ["parts"] = parts });
                continue;
            }

            string role = msg.Role == MessageRole.Assistant ? "model" : "user";
            var msgParts = new JsonArray();
            if (!string.IsNullOrEmpty(msg.Content))
            {
                msgParts.Add(new JsonObject { ["text"] = msg.Content });
            }
            foreach (ToolCall tc in msg.ToolCalls)
            {
                JsonNode argsNode = string.IsNullOrWhiteSpace(tc.ArgumentsJson)
                    ? new JsonObject()
                    : JsonNode.Parse(tc.ArgumentsJson) ?? new JsonObject();
                msgParts.Add(new JsonObject
                {
                    ["functionCall"] = new JsonObject
                    {
                        ["name"] = tc.Name,
                        ["args"] = argsNode
                    }
                });
            }

            if (msgParts.Count > 0)
            {
                contents.Add(new JsonObject { ["role"] = role, ["parts"] = msgParts });
            }
        }

        root["contents"] = contents;

        if (request.Tools.Count > 0)
        {
            var decls = new JsonArray();
            foreach (ToolDefinition tool in request.Tools)
            {
                JsonNode? schemaNode = StripUnsupportedSchemaFields(JsonNode.Parse(tool.ParametersSchema.GetRawText()));
                decls.Add(new JsonObject
                {
                    ["name"] = tool.Name,
                    ["description"] = tool.Description,
                    ["parameters"] = schemaNode ?? new JsonObject { ["type"] = "object" }
                });
            }

            root["tools"] = new JsonArray
            {
                new JsonObject { ["functionDeclarations"] = decls }
            };
        }

        return root;
    }

    internal LlmResponse ParseResponse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        var text = new StringBuilder();
        var toolCalls = new List<ToolCall>();
        string finishReason = "stop";

        if (root.TryGetProperty("candidates", out JsonElement candidates) && candidates.GetArrayLength() > 0)
        {
            JsonElement first = candidates[0];
            if (first.TryGetProperty("finishReason", out JsonElement fr) && fr.ValueKind == JsonValueKind.String)
            {
                finishReason = fr.GetString() ?? "stop";
            }

            if (first.TryGetProperty("content", out JsonElement content) &&
                content.TryGetProperty("parts", out JsonElement parts) &&
                parts.ValueKind == JsonValueKind.Array)
            {
                int idx = 0;
                foreach (JsonElement part in parts.EnumerateArray())
                {
                    if (part.TryGetProperty("text", out JsonElement t) && t.ValueKind == JsonValueKind.String)
                    {
                        if (text.Length > 0) text.AppendLine();
                        text.Append(t.GetString());
                    }
                    else if (part.TryGetProperty("functionCall", out JsonElement fc))
                    {
                        string name = fc.GetProperty("name").GetString() ?? string.Empty;
                        string argsJson = fc.TryGetProperty("args", out JsonElement args)
                            ? args.GetRawText()
                            : "{}";
                        toolCalls.Add(new ToolCall($"gemini_{idx++}_{Guid.NewGuid():N}"[..20], name, argsJson));
                    }
                }
            }
        }

        int inTok = 0;
        int outTok = 0;
        if (root.TryGetProperty("usageMetadata", out JsonElement usage))
        {
            if (usage.TryGetProperty("promptTokenCount", out JsonElement p) && p.TryGetInt32(out int pv)) inTok = pv;
            if (usage.TryGetProperty("candidatesTokenCount", out JsonElement c) && c.TryGetInt32(out int cv)) outTok = cv;
        }

        return new LlmResponse(text.ToString(), toolCalls, new TokenUsage(inTok, outTok), finishReason, ProviderName, ModelName);
    }

    private static JsonNode? StripUnsupportedSchemaFields(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            obj.Remove("additionalProperties");
            obj.Remove("$schema");
            obj.Remove("default");
            foreach (string key in obj.Select(kv => kv.Key).ToList())
            {
                StripUnsupportedSchemaFields(obj[key]);
            }
        }
        else if (node is JsonArray arr)
        {
            foreach (JsonNode? item in arr)
            {
                StripUnsupportedSchemaFields(item);
            }
        }
        return node;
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
                httpReq.Headers.Add("x-goog-api-key", _apiKey);

                using HttpResponseMessage resp = await _http.SendAsync(httpReq, ct);
                string respText = await resp.Content.ReadAsStringAsync(ct);
                if (resp.IsSuccessStatusCode)
                {
                    return respText;
                }

                bool retryable = resp.StatusCode == HttpStatusCode.TooManyRequests || (int)resp.StatusCode >= 500;
                if (!retryable || attempt == _maxRetries)
                {
                    throw new HttpRequestException($"Gemini API error {(int)resp.StatusCode}: {SecretRedactor.Redact(Truncate(respText, 600))}");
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

        throw last ?? new InvalidOperationException("Gemini API request failed after retries.");
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "...";
}
