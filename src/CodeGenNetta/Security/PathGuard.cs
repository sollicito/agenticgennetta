namespace CodeGenNetta.Security;

public sealed class PathGuard
{
    private readonly string _rootFullPath;

    public PathGuard(string rootDirectory)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory))
        {
            throw new ArgumentException("Root directory cannot be empty.", nameof(rootDirectory));
        }

        string full = Path.GetFullPath(rootDirectory);
        _rootFullPath = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public string RootPath => _rootFullPath;

    public string ResolveSafePath(string relativeOrAbsolutePath)
    {
        if (string.IsNullOrWhiteSpace(relativeOrAbsolutePath))
        {
            throw new ArgumentException("Path cannot be empty.", nameof(relativeOrAbsolutePath));
        }

        if (relativeOrAbsolutePath.Contains('\0'))
        {
            throw new UnauthorizedAccessException("Path contains invalid null character.");
        }

        string candidate = Path.IsPathRooted(relativeOrAbsolutePath)
            ? Path.GetFullPath(relativeOrAbsolutePath)
            : Path.GetFullPath(Path.Combine(_rootFullPath, relativeOrAbsolutePath));

        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        bool isRoot = string.Equals(candidate, _rootFullPath, comparison);
        bool isChild = candidate.StartsWith(_rootFullPath + Path.DirectorySeparatorChar, comparison);

        if (!isRoot && !isChild)
        {
            throw new UnauthorizedAccessException(
                $"Path traversal blocked: '{relativeOrAbsolutePath}' resolves outside workspace root '{_rootFullPath}'.");
        }

        return candidate;
    }

    public string GetRelativePath(string fullPath) =>
        Path.GetRelativePath(_rootFullPath, ResolveSafePath(fullPath));
}
