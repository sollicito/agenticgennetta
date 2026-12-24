using System.Text;

namespace CodeGenNetta.Infrastructure;

public interface IFileSystem
{
    bool DirectoryExists(string path);
    bool IsDirectoryEmpty(string path);
    void CreateDirectory(string path);
    bool FileExists(string path);
    Task<string> ReadAllTextAsync(string path, CancellationToken ct = default);
    Task WriteAllTextAsync(string path, string content, CancellationToken ct = default);
    Task WriteAllTextAtomicAsync(string path, string content, CancellationToken ct = default);
    Task AppendAllTextAsync(string path, string content, CancellationToken ct = default);
    Task<string[]> ReadAllLinesAsync(string path, CancellationToken ct = default);
    Task WriteAllLinesAsync(string path, IEnumerable<string> contents, CancellationToken ct = default);
    void DeleteFile(string path);
    string[] GetFiles(string path, string searchPattern, SearchOption searchOption = SearchOption.TopDirectoryOnly);
    string[] GetDirectories(string path);
    long GetFileLength(string path);
}

public sealed class FileSystem : IFileSystem
{
    public bool DirectoryExists(string path) => Directory.Exists(path);

    public bool IsDirectoryEmpty(string path) =>
        !Directory.Exists(path) || !Directory.EnumerateFileSystemEntries(path).Any();

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public bool FileExists(string path) => File.Exists(path);

    public Task<string> ReadAllTextAsync(string path, CancellationToken ct = default) =>
        File.ReadAllTextAsync(path, Encoding.UTF8, ct);

    public async Task WriteAllTextAsync(string path, string content, CancellationToken ct = default)
    {
        EnsureParentDirectory(path);
        await File.WriteAllTextAsync(path, content, new UTF8Encoding(false), ct);
    }

    public async Task WriteAllTextAtomicAsync(string path, string content, CancellationToken ct = default)
    {
        EnsureParentDirectory(path);
        string tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(tempPath, content, new UTF8Encoding(false), ct);
            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    public async Task AppendAllTextAsync(string path, string content, CancellationToken ct = default)
    {
        EnsureParentDirectory(path);
        await File.AppendAllTextAsync(path, content, new UTF8Encoding(false), ct);
    }

    public Task<string[]> ReadAllLinesAsync(string path, CancellationToken ct = default) =>
        File.ReadAllLinesAsync(path, Encoding.UTF8, ct);

    public async Task WriteAllLinesAsync(string path, IEnumerable<string> contents, CancellationToken ct = default)
    {
        EnsureParentDirectory(path);
        await File.WriteAllLinesAsync(path, contents, new UTF8Encoding(false), ct);
    }

    public void DeleteFile(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    public string[] GetFiles(string path, string searchPattern, SearchOption searchOption = SearchOption.TopDirectoryOnly) =>
        Directory.GetFiles(path, searchPattern, searchOption);

    public string[] GetDirectories(string path) => Directory.GetDirectories(path);

    public long GetFileLength(string path) => new FileInfo(path).Length;

    private static void EnsureParentDirectory(string filePath)
    {
        string? dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }
}
