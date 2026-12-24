using System.Net;
using System.Text;
using System.Text.Json;
using CodeGenNetta.Configuration;
using CodeGenNetta.Llm;
using FluentAssertions;

namespace CodeGenNetta.Tests;

public sealed class LlmClientTests
{
    private sealed class StubHttpHandler(Func<HttpRequestMessage, int, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public int CallCount { get; private set; }
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return responder(request, ++CallCount);
        }
    }

    [Fact]
    public async Task GeminiLlmClient_BuildsValidPayload_StripsAdditionalProperties_AndRetries429()
    {
        var handler = new StubHttpHandler((_, attempt) =>
        {
            if (attempt == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                {
                    Content = new StringContent("rate limited")
                };
            }
            const string json = """
                {
                  "candidates": [{
                    "finishReason": "STOP",
                    "content": {
                      "parts": [
                        { "text": "Checking workspace." },
                        { "functionCall": { "name": "inspect_workspace", "args": { "subpath": "." } } }
                      ]
                    }
                  }],
                  "usageMetadata": { "promptTokenCount": 120, "candidatesTokenCount": 35 }
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        });

        using var http = new HttpClient(handler);
        var client = new GeminiLlmClient(http, "AIzaFakeKey12345678901234567890", "gemini-2.5-flash", maxRetries: 2);
        using var schemaDoc = JsonDocument.Parse("""{"type":"object","properties":{"subpath":{"type":"string"}},"additionalProperties":false}""");

        LlmResponse resp = await client.CompleteAsync(new LlmRequest(
            "You are an agent.",
            [
                ChatMessage.User("Start"),
                ChatMessage.Assistant("", [new ToolCall("t1", "check_prerequisites", "{}")]),
                ChatMessage.Tool("t1", "check_prerequisites", "{\"ok\":true}")
            ],
            [new ToolDefinition("inspect_workspace", "List files", schemaDoc.RootElement.Clone())]));

        handler.CallCount.Should().Be(2);
        handler.LastRequest!.Headers.GetValues("x-goog-api-key").Should().ContainSingle().Which.Should().Be("AIzaFakeKey12345678901234567890");
        handler.LastBody.Should().NotContain("additionalProperties");
        handler.LastBody.Should().Contain("functionResponse");
        resp.Content.Should().Contain("Checking workspace");
        resp.ToolCalls.Should().ContainSingle(t => t.Name == "inspect_workspace");
        resp.Usage.InputTokens.Should().Be(120);
        resp.Usage.OutputTokens.Should().Be(35);
    }

    [Fact]
    public async Task OpenAiCompatibleLlmClient_ParsesToolCallsAndUsage()
    {
        var handler = new StubHttpHandler((_, _) =>
        {
            const string json = """
                {
                  "choices": [{
                    "finish_reason": "tool_calls",
                    "message": {
                      "role": "assistant",
                      "content": null,
                      "tool_calls": [{
                        "id": "call_abc",
                        "type": "function",
                        "function": { "name": "run_dotnet_build", "arguments": "{}" }
                      }]
                    }
                  }],
                  "usage": { "prompt_tokens": 200, "completion_tokens": 18 }
                }
                """;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        });

        using var http = new HttpClient(handler);
        var client = new OpenAiCompatibleLlmClient(http, "sk-fake-1234567890", "gpt-4o-mini", "https://example.invalid/v1");
        LlmResponse resp = await client.CompleteAsync(new LlmRequest("sys", [ChatMessage.User("build")], []));

        handler.LastRequest!.RequestUri!.ToString().Should().Be("https://example.invalid/v1/chat/completions");
        handler.LastRequest.Headers.Authorization!.Scheme.Should().Be("Bearer");
        resp.ToolCalls.Should().ContainSingle(t => t.Id == "call_abc" && t.Name == "run_dotnet_build");
        resp.Usage.TotalTokens.Should().Be(218);
    }

    [Fact]
    public void LlmClientFactory_AutoDetectsProviderOrReturnsActionableError()
    {
        var opts = new AgentOptions();
        (ILlmClient? none, string? err) = LlmClientFactory.TryCreate(opts, getEnv: _ => null);
        none.Should().BeNull();
        err.Should().Contain("GEMINI_API_KEY");

        (ILlmClient? gem, string? errG) = LlmClientFactory.TryCreate(opts, getEnv: k => k == "GEMINI_API_KEY" ? "key1" : null);
        errG.Should().BeNull();
        gem!.ProviderName.Should().Be("gemini");

        (ILlmClient? oai, string? errO) = LlmClientFactory.TryCreate(opts, getEnv: k => k == "OPENAI_API_KEY" ? "key2" : null);
        errO.Should().BeNull();
        oai!.ProviderName.Should().Be("openai");
    }
}
