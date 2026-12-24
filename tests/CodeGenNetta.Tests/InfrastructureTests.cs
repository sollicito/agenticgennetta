using CodeGenNetta.Infrastructure;
using FluentAssertions;

namespace CodeGenNetta.Tests;

public sealed class InfrastructureTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"cgn_infra_{Guid.NewGuid():N}");
    private readonly FileSystem _fs = new();

    public InfrastructureTests() => Directory.CreateDirectory(_tempDir);

    public void Dispose()
    {
        if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public async Task FileSystem_CoversAllReadWriteAtomicAndDeleteOperations()
    {
        _fs.DirectoryExists(_tempDir).Should().BeTrue();
        _fs.IsDirectoryEmpty(_tempDir).Should().BeTrue();

        string nested = Path.Combine(_tempDir, "sub", "note.txt");
        await _fs.WriteAllTextAsync(nested, "hello");
        _fs.FileExists(nested).Should().BeTrue();
        _fs.IsDirectoryEmpty(_tempDir).Should().BeFalse();
        (await _fs.ReadAllTextAsync(nested)).Should().Be("hello");

        await _fs.AppendAllTextAsync(nested, " world");
        (await _fs.ReadAllTextAsync(nested)).Should().Be("hello world");

        await _fs.WriteAllTextAtomicAsync(nested, "atomic");
        (await _fs.ReadAllTextAsync(nested)).Should().Be("atomic");
        _fs.GetFileLength(nested).Should().Be(6);

        await _fs.WriteAllLinesAsync(nested, ["line1", "line2"]);
        (await _fs.ReadAllLinesAsync(nested)).Should().Equal("line1", "line2");

        _fs.GetFiles(_tempDir, "*.txt", SearchOption.AllDirectories).Should().ContainSingle();
        _fs.GetDirectories(_tempDir).Should().ContainSingle();

        _fs.DeleteFile(nested);
        _fs.FileExists(nested).Should().BeFalse();
        _fs.FileExists(Path.Combine(_tempDir, "missing_12345.txt")).Should().BeFalse();
    }

    [Fact]
    public async Task ProcessRunner_CapturesOutput_RedactsCommand_AndHandlesMissingExecutable()
    {
        var runner = new ProcessRunner(TimeSpan.FromSeconds(15));
        ProcessResult ok = await runner.RunAsync("dotnet", ["--version"], _tempDir);
        ok.Success.Should().BeTrue();
        ok.StandardOutput.Should().NotBeNullOrWhiteSpace();
        ok.RedactedCommand.Should().Be("dotnet --version");

        ProcessResult missing = await runner.RunAsync("definitely_nonexistent_binary_cgn_999", ["Pwd=Secret123"], _tempDir);
        missing.Success.Should().BeFalse();
        missing.RedactedCommand.Should().NotContain("Secret123");
        missing.StandardError.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task ProcessRunner_EnforcesTimeout()
    {
        var runner = new ProcessRunner();
        (string cmd, string[] args) = OperatingSystem.IsWindows()
            ? ("ping", new[] { "-n", "10", "127.0.0.1" })
            : ("sleep", new[] { "10" });

        ProcessResult res = await runner.RunAsync(cmd, args, _tempDir, timeout: TimeSpan.FromMilliseconds(250));
        res.TimedOut.Should().BeTrue();
        res.Success.Should().BeFalse();
    }
}
