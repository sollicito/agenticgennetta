using CodeGenNetta.Generation;
using CodeGenNetta.Infrastructure;
using CodeGenNetta.Memory;
using CodeGenNetta.Observability;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace CodeGenNetta.Tests;

public sealed class MigrationPipelineTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"cgn_pipe_{Guid.NewGuid():N}");
    private readonly FileSystem _fs = new();
    private readonly Mock<IProcessRunner> _proc = new();
    private readonly JsonMemoryStore _memory;
    private readonly MigrationPipeline _pipeline;

    public MigrationPipelineTests()
    {
        Directory.CreateDirectory(_tempDir);
        _memory = new JsonMemoryStore(Path.Combine(_tempDir, ".state"), _fs);
        _pipeline = new MigrationPipeline(
            _proc.Object,
            _fs,
            new ModelEnricher(_fs),
            new ModelAnalyzer(_fs),
            _memory,
            NullLogger<MigrationPipeline>.Instance,
            maxRetries: 1);

        _proc.Setup(p => p.RunAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<string>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string cmd, IReadOnlyList<string> args, string _, TimeSpan? _, CancellationToken _) =>
                new ProcessResult(0, "ok", string.Empty, TimeSpan.FromMilliseconds(5), false, $"{cmd} {string.Join(' ', args)}"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public async Task ExecuteAsync_DryRun_DoesNotInvokeDotnetOrWriteFiles()
    {
        string outDir = Path.Combine(_tempDir, "dry");
        MigrationRequest req = MigrationRequest.CreateValidated("Server=.;Database=Shop;", "ShopApp", outDir, dryRun: true);

        RunReport report = await _pipeline.ExecuteAsync(req, "mig-dry");
        report.Status.Should().Be("succeeded");
        report.Warnings.Should().BeEmpty();
        _proc.Verify(p => p.RunAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<string>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()), Times.Never);
        Directory.Exists(outDir).Should().BeFalse();
    }

    [Fact]
    public async Task ExecuteAsync_RejectsNonEmptyDirectoryWithoutForce()
    {
        string outDir = Path.Combine(_tempDir, "existing");
        Directory.CreateDirectory(outDir);
        await File.WriteAllTextAsync(Path.Combine(outDir, "keep.txt"), "data");

        MigrationRequest req = MigrationRequest.CreateValidated("Server=.;Database=Shop;", "ShopApp", outDir, force: false);
        RunReport report = await _pipeline.ExecuteAsync(req, "mig-block");
        report.Status.Should().Be("failed");
        report.Errors.Should().ContainSingle(e => e.Contains("not empty"));
    }

    [Fact]
    public async Task ExecuteAsync_AddsInMemoryPackage_SkipsKeyless_KeepsSecretsOutOfAppSettings_AndSupportsResume()
    {
        string outDir = Path.Combine(_tempDir, "out");
        MigrationRequest req = MigrationRequest.CreateValidated(
            "Server=.;Database=Shop;Password=SuperSecretPassword;",
            "ShopApp",
            outDir,
            compatibilityLevel: 120,
            writeDevConnectionString: false,
            force: true);

        // Pre-seed simulated MVC Program.cs, appsettings.json, and scaffolded models
        _proc.Setup(p => p.RunAsync("dotnet", It.Is<IReadOnlyList<string>>(a => a.Contains("scaffold")), It.IsAny<string>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                await _fs.WriteAllTextAsync(Path.Combine(req.ProjectPath, "Program.cs"),
                    "var builder = WebApplication.CreateBuilder(args);\nbuilder.Services.AddControllersWithViews();\nvar app = builder.Build();\napp.Run();\n");
                await _fs.WriteAllTextAsync(Path.Combine(req.ProjectPath, "appsettings.json"), "{}\n");
                await _fs.WriteAllTextAsync(Path.Combine(req.ModelsPath, "ShopAppContext.cs"),
                    "public class ShopAppContext\n{\n    protected override void OnModelCreating(ModelBuilder modelBuilder)\n    {\n        modelBuilder.Entity<SalesView>(e => { e.HasNoKey(); });\n    }\n}\n");
                await _fs.WriteAllTextAsync(Path.Combine(req.ModelsPath, "Product.cs"),
                    "namespace ShopApp.Models;\npublic class Product\n{\n    public int Id { get; set; }\n    public string ProductName { get; set; } = \"\";\n}\n");
                await _fs.WriteAllTextAsync(Path.Combine(req.ModelsPath, "SalesView.cs"),
                    "namespace ShopApp.Models;\npublic class SalesView\n{\n    public int Total { get; set; }\n}\n");
                await _fs.WriteAllTextAsync(Path.Combine(req.TestProjectPath, "UnitTest1.cs"), "// template");
                return new ProcessResult(0, "scaffolded", "", TimeSpan.FromMilliseconds(10), false, "dotnet ef");
            });

        RunReport report = await _pipeline.ExecuteAsync(req, "mig-1");
        report.Status.Should().Be("succeeded_with_warnings");
        report.Warnings.Should().Contain(w => w.Contains("SalesView"));

        // Verify InMemory package installed with --no-restore followed by a single restore
        _proc.Verify(p => p.RunAsync("dotnet", It.Is<IReadOnlyList<string>>(a => a.Contains("Microsoft.EntityFrameworkCore.InMemory") && a.Contains("--no-restore")), req.TestProjectPath, It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()), Times.Once);
        _proc.Verify(p => p.RunAsync("dotnet", It.Is<IReadOnlyList<string>>(a => a.Count > 0 && a[0] == "restore"), req.ProjectPath, It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()), Times.Once);
        _proc.Verify(p => p.RunAsync("dotnet", It.Is<IReadOnlyList<string>>(a => a.Count > 0 && a[0] == "restore"), req.TestProjectPath, It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()), Times.Once);

        // Verify keyless model was NOT passed to aspnet-codegenerator, and keyed model used --no-build before controller
        report.Steps.Should().Contain(s => s.Name == "build_before_scaffold" && s.Status == "ok");
        _proc.Verify(p => p.RunAsync("dotnet", It.Is<IReadOnlyList<string>>(a => a.Contains("SalesViewController")), It.IsAny<string>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()), Times.Never);
        _proc.Verify(p => p.RunAsync("dotnet", It.Is<IReadOnlyList<string>>(a => a.Count >= 3 && a[1] == "--no-build" && a[2] == "controller" && a.Contains("ProductController")), It.IsAny<string>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()), Times.Once);

        // Verify no secret or Windows Integrated Auth placeholder leaked into Program.cs or appsettings.json
        (await _fs.ReadAllTextAsync(Path.Combine(req.ProjectPath, "Program.cs"))).Should().NotContain("SuperSecretPassword");
        string appSettings = await _fs.ReadAllTextAsync(Path.Combine(req.ProjectPath, "appsettings.json"));
        appSettings.Should().NotContain("SuperSecretPassword");
        appSettings.Should().NotContain("Trusted_Connection");
        appSettings.Should().Contain("YOUR_SERVER");
        _fs.FileExists(Path.Combine(req.ProjectPath, "appsettings.Development.json")).Should().BeFalse();
        (await _fs.ReadAllTextAsync(Path.Combine(outDir, ".gitignore"))).Should().Contain("appsettings.Development.json");

        // Verify generated README includes user-secrets guidance and no secrets
        string readmePath = Path.Combine(outDir, "README.md");
        _fs.FileExists(readmePath).Should().BeTrue();
        string readme = await _fs.ReadAllTextAsync(readmePath);
        readme.Should().Contain("dotnet user-secrets");
        readme.Should().Contain("UseCompatibilityLevel(120)");
        readme.Should().NotContain("SuperSecretPassword");

        // Verify template UnitTest1.cs removed and ProductControllerTests.cs uses real InMemory DbContext
        _fs.FileExists(Path.Combine(req.TestProjectPath, "UnitTest1.cs")).Should().BeFalse();
        string genTest = await _fs.ReadAllTextAsync(Path.Combine(req.TestProjectPath, "ProductControllerTests.cs"));
        genTest.Should().Contain("new ShopAppContext(options)");

        // Resume run skips already-completed steps
        MigrationRequest resumedReq = req with { ResumeRunId = "mig-1" };
        RunReport resumed = await _pipeline.ExecuteAsync(resumedReq, "mig-1");
        resumed.Steps.Should().OnlyContain(s => s.Status == "skipped");
    }

    [Fact]
    public async Task ConfigureProgramAndSettingsAsync_WhenWriteDevEnabled_WritesDevSettingsAndKeepsAppSettingsClean()
    {
        const string conn = "Server=192.0.2.10,1433;Database=DemoDb;User Id=demo;Password=TestOnlyNotReal123!;Encrypt=False;TrustServerCertificate=True;";
        string outDir = Path.Combine(_tempDir, "devconn");
        MigrationRequest req = MigrationRequest.CreateValidated(
            conn,
            "DemoDbApp",
            outDir,
            writeDevConnectionString: true,
            force: true);

        await _fs.WriteAllTextAsync(Path.Combine(req.ProjectPath, "Program.cs"),
            "var builder = WebApplication.CreateBuilder(args);\nbuilder.Services.AddControllersWithViews();\nvar app = builder.Build();\napp.Run();\n");
        await _fs.WriteAllTextAsync(Path.Combine(req.ProjectPath, "appsettings.json"), "{}\n");
        await _fs.WriteAllTextAsync(Path.Combine(req.ProjectPath, "appsettings.Development.json"), "{\"Logging\":{\"LogLevel\":{\"Default\":\"Information\"}}}\n");

        string msg = await _pipeline.ConfigureProgramAndSettingsAsync(req);
        msg.Should().Contain("appsettings.Development.json");

        string appSettings = await _fs.ReadAllTextAsync(Path.Combine(req.ProjectPath, "appsettings.json"));
        appSettings.Should().NotContain("TestOnlyNotReal123!");
        appSettings.Should().NotContain("Trusted_Connection");

        string devSettings = await _fs.ReadAllTextAsync(Path.Combine(req.ProjectPath, "appsettings.Development.json"));
        devSettings.Should().Contain(conn);
        devSettings.Should().Contain("Logging");

        string program = await _fs.ReadAllTextAsync(Path.Combine(req.ProjectPath, "Program.cs"));
        program.Should().NotContain("TestOnlyNotReal123!");

        string gitIgnore = await _fs.ReadAllTextAsync(Path.Combine(outDir, ".gitignore"));
        gitIgnore.Should().Contain("appsettings.Development.json");

        string readme = await _fs.ReadAllTextAsync(Path.Combine(outDir, "README.md"));
        readme.Should().Contain("pre-configured");
        readme.Should().NotContain("TestOnlyNotReal123!");
    }

    [Fact]
    public async Task ScaffoldDbContextAsync_ForwardsDataAnnotationsAndUseDatabaseNamesFlags()
    {
        string outDir = Path.Combine(_tempDir, "flags");
        MigrationRequest req = MigrationRequest.CreateValidated(
            "Server=.;Database=ProductsDB;",
            "ProductsDBApp",
            outDir,
            useDataAnnotations: true,
            useDatabaseNames: true,
            force: true);

        await _pipeline.ScaffoldDbContextAsync(req);

        _proc.Verify(p => p.RunAsync(
            "dotnet",
            It.Is<IReadOnlyList<string>>(a =>
                a.Contains("scaffold") &&
                a.Contains("--data-annotations") &&
                a.Contains("--use-database-names") &&
                a.Contains("--no-onconfiguring")),
            req.ProjectPath,
            It.IsAny<TimeSpan?>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CheckPrerequisitesAsync_ReadsVersionsFromDotnetToolList()
    {
        _proc.Setup(p => p.RunAsync("dotnet", It.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "--version" })), It.IsAny<string>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessResult(0, "8.0.404", "", TimeSpan.Zero, false, "dotnet --version"));
        _proc.Setup(p => p.RunAsync("dotnet", It.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "tool", "list" })), It.IsAny<string>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessResult(1, "", "No manifest", TimeSpan.Zero, false, "dotnet tool list"));
        _proc.Setup(p => p.RunAsync("dotnet", It.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "tool", "list", "-g" })), It.IsAny<string>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessResult(0, "Package Id Version Commands\n---\ndotnet-ef 8.0.11 dotnet-ef\ndotnet-aspnet-codegenerator 8.0.7 dotnet-aspnet-codegenerator\n", "", TimeSpan.Zero, false, "dotnet tool list -g"));

        PrerequisiteReport report = await _pipeline.CheckPrerequisitesAsync(_tempDir);
        report.AllReady.Should().BeTrue();
        report.Checks.Should().Contain(c => c.Name == "dotnet-ef" && c.Detail == "8.0.11 (global)");
        report.Checks.Should().Contain(c => c.Name == "dotnet-aspnet-codegenerator" && c.Detail == "8.0.7 (global)");
    }
}
