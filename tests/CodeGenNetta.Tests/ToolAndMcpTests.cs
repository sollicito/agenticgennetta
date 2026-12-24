using System.Text.Json;
using System.Text.Json.Nodes;
using CodeGenNetta.Generation;
using CodeGenNetta.Infrastructure;
using CodeGenNetta.Mcp;
using CodeGenNetta.Memory;
using CodeGenNetta.Security;
using CodeGenNetta.Tools;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace CodeGenNetta.Tests;

public sealed class ToolAndMcpTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"cgn_mcp_{Guid.NewGuid():N}");
    private readonly FileSystem _fs = new();
    private readonly ToolRegistry _registry = new(MigrationTools.CreateAll());
    private readonly JsonMemoryStore _memory;
    private readonly ToolExecutionContext _ctx;

    public ToolAndMcpTests()
    {
        Directory.CreateDirectory(_tempDir);
        string work = Path.Combine(_tempDir, "work");
        Directory.CreateDirectory(work);
        _memory = new JsonMemoryStore(Path.Combine(_tempDir, ".state"), _fs);
        var proc = new Mock<IProcessRunner>();
        var pipeline = new MigrationPipeline(proc.Object, _fs, new ModelEnricher(_fs), new ModelAnalyzer(_fs), _memory, NullLogger<MigrationPipeline>.Instance);
        var req = MigrationRequest.CreateValidated("Server=.;Database=TestDb;", "TestApp", work);
        _ctx = new ToolExecutionContext
        {
            RunId = "mcp-test",
            Request = req,
            PathGuard = new PathGuard(work),
            FileSystem = _fs,
            Pipeline = pipeline,
            MemoryStore = _memory
        };
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public async Task ToolRegistry_ValidatesSchema_BlocksTraversal_AndEnforcesApproval()
    {
        // Missing required property + unknown property
        ToolResult bad = await _registry.ExecuteAsync("read_file", """{"unknown":1}""", _ctx, new AutoApproveGate());
        bad.Success.Should().BeFalse();
        bad.ErrorCode.Should().Be("INVALID_ARGUMENTS");
        bad.Output.Should().Contain("path");

        // Path traversal blocked
        ToolResult escape = await _registry.ExecuteAsync("read_file", """{"path":"../../etc/passwd"}""", _ctx, new AutoApproveGate());
        escape.Success.Should().BeFalse();
        escape.ErrorCode.Should().Be("PATH_FORBIDDEN");

        // Mutating tool denied by gate
        ToolResult denied = await _registry.ExecuteAsync("write_file", """{"path":"a.txt","content":"hi"}""", _ctx, new DenyMutatingGate());
        denied.Success.Should().BeFalse();
        denied.ErrorCode.Should().Be("APPROVAL_DENIED");

        // Approved write -> patch -> read -> search -> delete
        (await _registry.ExecuteAsync("write_file", """{"path":"a.cs","content":"var x = 1;\nvar y = 2;"}""", _ctx, new AutoApproveGate())).Success.Should().BeTrue();
        (await _registry.ExecuteAsync("patch_file", """{"path":"a.cs","target":"var x = 1;","replacement":"var x = 42;"}""", _ctx, new AutoApproveGate())).Success.Should().BeTrue();
        ToolResult read = await _registry.ExecuteAsync("read_file", """{"path":"a.cs"}""", _ctx, new AutoApproveGate());
        read.Output.Should().Contain("var x = 42;");
        ToolResult search = await _registry.ExecuteAsync("search_files", """{"pattern":"42"}""", _ctx, new AutoApproveGate());
        search.Output.Should().Contain("a.cs:1");
        (await _registry.ExecuteAsync("delete_file", """{"path":"a.cs"}""", _ctx, new AutoApproveGate())).Success.Should().BeTrue();
    }

    [Fact]
    public async Task McpServer_HandlesInitializeToolsResourcesPromptsAndErrors()
    {
        await _memory.SeedDefaultsIfEmptyAsync();
        var server = new McpServer(_registry, _ctx, new AutoApproveGate(), _memory);

        JsonNode init = JsonNode.Parse((await server.HandleMessageAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}"""))!)!;
        init["result"]!["protocolVersion"]!.GetValue<string>().Should().Be(McpServer.ProtocolVersion);

        // Notification produces no response
        (await server.HandleMessageAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""")).Should().BeNull();

        JsonNode tools = JsonNode.Parse((await server.HandleMessageAsync("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}"""))!)!;
        tools["result"]!["tools"]!.AsArray().Count.Should().BeGreaterThanOrEqualTo(20);

        JsonNode call = JsonNode.Parse((await server.HandleMessageAsync("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"inspect_workspace","arguments":{}}}"""))!)!;
        call["result"]!["isError"]!.GetValue<bool>().Should().BeFalse();

        JsonNode res = JsonNode.Parse((await server.HandleMessageAsync("""{"jsonrpc":"2.0","id":4,"method":"resources/read","params":{"uri":"codegennetta://memories"}}"""))!)!;
        res["result"]!["contents"]![0]!["text"]!.GetValue<string>().Should().Contain("UseCompatibilityLevel(120)");

        JsonNode prompt = JsonNode.Parse((await server.HandleMessageAsync("""{"jsonrpc":"2.0","id":5,"method":"prompts/get","params":{"name":"migrate-sql2014","arguments":{"database":"Shop","solution":"ShopApp"}}}"""))!)!;
        prompt["result"]!["messages"]![0]!["content"]!["text"]!.GetValue<string>().Should().Contain("ShopApp");

        JsonNode unknown = JsonNode.Parse((await server.HandleMessageAsync("""{"jsonrpc":"2.0","id":6,"method":"nope"}"""))!)!;
        unknown["error"]!["code"]!.GetValue<int>().Should().Be(-32601);

        JsonNode parseErr = JsonNode.Parse((await server.HandleMessageAsync("{bad json"))!)!;
        parseErr["error"]!["code"]!.GetValue<int>().Should().Be(-32700);
    }

    [Fact]
    public async Task PolicyApprovalGate_RemembersSessionApproval()
    {
        using var reader = new StringReader("a\n");
        using var writer = new StringWriter();
        var gate = new PolicyApprovalGate(new ConsoleApprovalGate(reader, writer));
        _registry.TryGetTool("write_file", out ITool tool).Should().BeTrue();

        (await gate.RequestApprovalAsync(tool, "{}")).Should().Be(ApprovalDecision.Approved);
        // Second call must succeed even though stdin is exhausted
        (await gate.RequestApprovalAsync(tool, "{}")).Should().Be(ApprovalDecision.Approved);
    }
}
