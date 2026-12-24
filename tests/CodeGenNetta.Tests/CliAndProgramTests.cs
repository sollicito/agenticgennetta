using CodeGenNetta.Configuration;
using FluentAssertions;

namespace CodeGenNetta.Tests;

public sealed class CliAndProgramTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"cgn_cli_{Guid.NewGuid():N}");

    public CliAndProgramTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void CliParser_SupportsBackwardCompatiblePositionalConnectionStringAndFlags()
    {
        CliParseResult r = CliParser.Parse(["Server=.;Database=Shop;", "--output", "ShopApp", "--dir", "./out", "--tables", "Product,Order", "--compat-level", "120", "--dry-run"]);
        r.Command.Should().Be(CliCommandKind.Migrate);
        r.ConnectionString.Should().Be("Server=.;Database=Shop;");
        r.OutputName.Should().Be("ShopApp");
        r.Tables.Should().Equal("Product", "Order");
        r.CompatibilityLevel.Should().Be(120);
        r.DryRun.Should().BeTrue();
    }

    [Fact]
    public void CliParser_SupportsServeCommandAndPort()
    {
        CliParseResult r = CliParser.Parse(["serve", "--port", "9090", "--verbose"]);
        r.Command.Should().Be(CliCommandKind.Serve);
        r.Port.Should().Be(9090);
        r.Verbose.Should().BeTrue();

        CliParser.Parse(["serve", "--port", "99999"]).Command.Should().Be(CliCommandKind.Error);
    }

    [Fact]
    public void CliParser_RejectsUnknownOptionsAndInvalidCompatLevel()
    {
        CliParser.Parse(["--nope"]).Command.Should().Be(CliCommandKind.Error);
        CliParser.Parse(["migrate", "Server=.;", "--compat-level", "50"]).Command.Should().Be(CliCommandKind.Error);
        CliParser.Parse(["memory", "bogus"]).Command.Should().Be(CliCommandKind.Error);
    }

    [Fact]
    public async Task Program_HandlesHelpVersionMemoryAndDryRunMigrate()
    {
        string state = Path.Combine(_tempDir, ".state");
        string outDir = Path.Combine(_tempDir, "out");

        var stdout = new StringWriter();
        var stderr = new StringWriter();

        (await Program.RunAsync(["--help"], stdout, stderr, TextReader.Null)).Should().Be(0);
        stdout.ToString().Should().Contain("CodeGenNetta");

        stdout = new StringWriter();
        (await Program.RunAsync(["version"], stdout, stderr, TextReader.Null)).Should().Be(0);
        stdout.ToString().Should().Contain("1.0.0");

        stdout = new StringWriter();
        (await Program.RunAsync(["memory", "seed", "--state-dir", state], stdout, stderr, TextReader.Null)).Should().Be(0);
        stdout.ToString().Should().Contain("Seeded");

        stdout = new StringWriter();
        (await Program.RunAsync(["memory", "search", "OPENJSON", "--state-dir", state], stdout, stderr, TextReader.Null)).Should().Be(0);
        stdout.ToString().Should().Contain("UseCompatibilityLevel(120)");

        // Agent without API key returns error unless --fallback is set
        stderr = new StringWriter();
        (await Program.RunAsync(["agent", "Server=.;Database=Shop;", "--state-dir", state], stdout, stderr, TextReader.Null, getEnv: _ => null)).Should().Be(1);
        stderr.ToString().Should().Contain("GEMINI_API_KEY");

        // Agent with --fallback + --dry-run runs deterministic pipeline and records trace + history
        stdout = new StringWriter();
        stderr = new StringWriter();
        int code = await Program.RunAsync(["agent", "Server=.;Database=Shop;", "--output", "ShopApp", "--dir", outDir, "--state-dir", state, "--fallback", "--dry-run"], stdout, stderr, TextReader.Null, getEnv: _ => null);
        code.Should().Be(0);
        stdout.ToString().Should().Contain("Status:");

        stdout = new StringWriter();
        (await Program.RunAsync(["history", "--state-dir", state], stdout, stderr, TextReader.Null)).Should().Be(0);
        stdout.ToString().Should().Contain("ShopApp");

        stdout = new StringWriter();
        (await Program.RunAsync(["trace", "latest", "--state-dir", state], stdout, stderr, TextReader.Null)).Should().Be(0);
        stdout.ToString().Should().Contain("pipeline.migrate");
    }
}
