using System.Text.Json;
using System.Text.Json.Nodes;
using CodeGenNetta.Memory;
using CodeGenNetta.Observability;
using CodeGenNetta.Tools;

namespace CodeGenNetta.Mcp;

/// <summary>
/// Model Context Protocol (MCP) JSON-RPC 2.0 server over newline-delimited stdio (protocol 2024-11-05).
/// Exposes CodeGenNetta's validated ToolRegistry, resources (memories/reports), and reusable prompts.
/// </summary>
public sealed class McpServer
{
    public const string ProtocolVersion = "2024-11-05";

    private readonly ToolRegistry _tools;
    private readonly ToolExecutionContext _context;
    private readonly IApprovalGate _approvalGate;
    private readonly IMemoryStore _memoryStore;

    private static readonly JsonSerializerOptions PrettyJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    public McpServer(
        ToolRegistry tools,
        ToolExecutionContext context,
        IApprovalGate approvalGate,
        IMemoryStore memoryStore)
    {
        _tools = tools;
        _context = context;
        _approvalGate = approvalGate;
        _memoryStore = memoryStore;
    }

    public async Task RunAsync(TextReader input, TextWriter output, CancellationToken ct = default)
    {
        while (!ct.IsCancellationRequested)
        {
            string? line = await input.ReadLineAsync(ct);
            if (line is null)
            {
                break;
            }
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            string? response = await HandleMessageAsync(line, ct);
            if (response is not null)
            {
                await output.WriteLineAsync(response);
                await output.FlushAsync(ct);
            }
        }
    }

    public async Task<string?> HandleMessageAsync(string rawJson, CancellationToken ct = default)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(rawJson);
        }
        catch (JsonException ex)
        {
            return ErrorResponse(null, -32700, $"Parse error: {ex.Message}");
        }

        if (node is not JsonObject req || req["method"]?.GetValue<string>() is not string method)
        {
            return ErrorResponse(node?["id"]?.DeepClone(), -32600, "Invalid JSON-RPC request: missing 'method'.");
        }

        JsonNode? id = req["id"]?.DeepClone();
        JsonObject? @params = req["params"] as JsonObject;
        bool isNotification = id is null;

        try
        {
            JsonNode? result = method switch
            {
                "initialize" => HandleInitialize(),
                "notifications/initialized" or "initialized" or "notifications/cancelled" => null,
                "ping" => new JsonObject(),
                "tools/list" => HandleToolsList(),
                "tools/call" => await HandleToolsCallAsync(@params, ct),
                "resources/list" => HandleResourcesList(),
                "resources/read" => await HandleResourcesReadAsync(@params, ct),
                "prompts/list" => HandlePromptsList(),
                "prompts/get" => HandlePromptsGet(@params),
                _ => throw new McpMethodNotFoundException($"Method not found: '{method}'.")
            };

            if (isNotification)
            {
                return null;
            }

            var envelope = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id,
                ["result"] = result ?? new JsonObject()
            };
            return envelope.ToJsonString();
        }
        catch (McpMethodNotFoundException ex)
        {
            return isNotification ? null : ErrorResponse(id, -32601, ex.Message);
        }
        catch (ArgumentException ex)
        {
            return isNotification ? null : ErrorResponse(id, -32602, ex.Message);
        }
        catch (Exception ex)
        {
            return isNotification ? null : ErrorResponse(id, -32603, ex.Message);
        }
    }

    private static JsonObject HandleInitialize() => new()
    {
        ["protocolVersion"] = ProtocolVersion,
        ["capabilities"] = new JsonObject
        {
            ["tools"] = new JsonObject { ["listChanged"] = false },
            ["resources"] = new JsonObject { ["subscribe"] = false, ["listChanged"] = false },
            ["prompts"] = new JsonObject { ["listChanged"] = false }
        },
        ["serverInfo"] = new JsonObject
        {
            ["name"] = Telemetry.ServiceName,
            ["version"] = Telemetry.ServiceVersion
        }
    };

    private JsonObject HandleToolsList()
    {
        var arr = new JsonArray();
        foreach (ITool tool in _tools.AllTools.Where(t => t.Name != "delegate_to_specialist"))
        {
            arr.Add(new JsonObject
            {
                ["name"] = tool.Name,
                ["description"] = tool.Description,
                ["inputSchema"] = JsonNode.Parse(tool.InputSchema.GetRawText()),
                ["annotations"] = new JsonObject
                {
                    ["readOnlyHint"] = tool.RiskLevel == ToolRiskLevel.ReadOnly,
                    ["destructiveHint"] = tool.RiskLevel == ToolRiskLevel.Destructive,
                    ["idempotentHint"] = tool.IsIdempotent
                }
            });
        }
        return new JsonObject { ["tools"] = arr };
    }

    private async Task<JsonObject> HandleToolsCallAsync(JsonObject? @params, CancellationToken ct)
    {
        string? name = @params?["name"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("tools/call requires 'params.name'.");
        }

        string argsJson = @params?["arguments"]?.ToJsonString() ?? "{}";
        ToolResult result = await _tools.ExecuteAsync(name, argsJson, _context, _approvalGate, ct: ct);

        return new JsonObject
        {
            ["isError"] = !result.Success,
            ["content"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = result.ToJson()
                }
            }
        };
    }

    private static JsonObject HandleResourcesList() => new()
    {
        ["resources"] = new JsonArray
        {
            new JsonObject
            {
                ["uri"] = "codegennetta://memories",
                ["name"] = "Long-Term Migration Memory",
                ["description"] = "Stored rules, lessons, and compiler-error fixes learned across migration runs.",
                ["mimeType"] = "application/json"
            },
            new JsonObject
            {
                ["uri"] = "codegennetta://reports/latest",
                ["name"] = "Latest Migration Run Report",
                ["description"] = "Telemetry, token usage, steps, warnings, and errors from the most recent run.",
                ["mimeType"] = "application/json"
            }
        }
    };

    private async Task<JsonObject> HandleResourcesReadAsync(JsonObject? @params, CancellationToken ct)
    {
        string? uri = @params?["uri"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(uri))
        {
            throw new ArgumentException("resources/read requires 'params.uri'.");
        }

        string text = uri switch
        {
            "codegennetta://memories" => JsonSerializer.Serialize(await _memoryStore.ListMemoriesAsync(ct: ct), PrettyJson),
            "codegennetta://reports/latest" => JsonSerializer.Serialize(await _memoryStore.LoadReportAsync("latest", ct) ?? (object)new { message = "No runs recorded yet." }, PrettyJson),
            _ => throw new ArgumentException($"Unknown resource URI: '{uri}'.")
        };

        return new JsonObject
        {
            ["contents"] = new JsonArray
            {
                new JsonObject
                {
                    ["uri"] = uri,
                    ["mimeType"] = "application/json",
                    ["text"] = text
                }
            }
        };
    }

    private static JsonObject HandlePromptsList() => new()
    {
        ["prompts"] = new JsonArray
        {
            new JsonObject
            {
                ["name"] = "migrate-sql2014",
                ["description"] = "Guided workflow to migrate a SQL Server 2014 database to .NET 8 MVC + REST API + xUnit tests.",
                ["arguments"] = new JsonArray
                {
                    new JsonObject { ["name"] = "database", ["description"] = "Target database name", ["required"] = true },
                    new JsonObject { ["name"] = "solution", ["description"] = "Output solution name", ["required"] = true }
                }
            },
            new JsonObject
            {
                ["name"] = "repair-build",
                ["description"] = "Diagnose and minimally repair compiler errors in the generated .NET 8 solution.",
                ["arguments"] = new JsonArray()
            }
        }
    };

    private static JsonObject HandlePromptsGet(JsonObject? @params)
    {
        string? name = @params?["name"]?.GetValue<string>();
        JsonObject? arguments = @params?["arguments"] as JsonObject;

        string text = name switch
        {
            "migrate-sql2014" =>
                $"Migrate SQL Server database '{arguments?["database"]?.GetValue<string>() ?? "TargetDb"}' into '{arguments?["solution"]?.GetValue<string>() ?? "GeneratedApp"}'. " +
                "Check prerequisites, scaffold with EF Core (UseCompatibilityLevel 120), run analyze_models to skip keyless entities, enrich models, configure Program.cs + Swagger + appsettings.json placeholder, scaffold controllers and InMemory tests, then verify with run_dotnet_build and run_dotnet_test.",
            "repair-build" =>
                "Run run_dotnet_build, inspect each compiler error via read_file/search_files, check search_memory for known fixes, apply minimal patch_file edits, re-verify with run_dotnet_build, and store reusable lessons with save_memory.",
            _ => throw new ArgumentException($"Unknown prompt: '{name}'.")
        };

        return new JsonObject
        {
            ["description"] = $"Prompt '{name}'",
            ["messages"] = new JsonArray
            {
                new JsonObject
                {
                    ["role"] = "user",
                    ["content"] = new JsonObject { ["type"] = "text", ["text"] = text }
                }
            }
        };
    }

    private static string ErrorResponse(JsonNode? id, int code, string message) =>
        new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["error"] = new JsonObject
            {
                ["code"] = code,
                ["message"] = message
            }
        }.ToJsonString();

    private sealed class McpMethodNotFoundException(string message) : Exception(message);
}
