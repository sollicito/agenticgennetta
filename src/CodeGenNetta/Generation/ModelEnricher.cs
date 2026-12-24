using System.Text.RegularExpressions;
using CodeGenNetta.Infrastructure;
using Humanizer;

namespace CodeGenNetta.Generation;

public sealed record EnrichmentReport(int FilesScanned, int FilesModified, int AttributesAdded);

public interface IModelEnricher
{
    Task<EnrichmentReport> EnrichModelsAsync(string modelsPath, string contextName, CancellationToken ct = default);
}

public sealed partial class ModelEnricher : IModelEnricher
{
    private const string DataAnnotationsUsing = "using System.ComponentModel.DataAnnotations;";
    private readonly IFileSystem _fileSystem;

    // Matches public scalar auto-properties; skips virtual navigation properties, static, and const members.
    [GeneratedRegex(@"^(?<indent>\s*)public\s+(?:(required|override|new)\s+)*(?<type>[\w\?<>\[\]\.]+)\s+(?<name>[A-Za-z_]\w*)\s*\{\s*get\s*;", RegexOptions.Compiled)]
    private static partial Regex ScalarPropertyRegex();

    public ModelEnricher(IFileSystem fileSystem)
    {
        _fileSystem = fileSystem;
    }

    public async Task<EnrichmentReport> EnrichModelsAsync(string modelsPath, string contextName, CancellationToken ct = default)
    {
        if (!_fileSystem.DirectoryExists(modelsPath))
        {
            return new EnrichmentReport(0, 0, 0);
        }

        string[] files = _fileSystem.GetFiles(modelsPath, "*.cs");
        int scanned = 0;
        int modified = 0;
        int added = 0;

        foreach (string file in files)
        {
            ct.ThrowIfCancellationRequested();
            string name = Path.GetFileNameWithoutExtension(file);
            if (name.Equals(contextName, StringComparison.OrdinalIgnoreCase) ||
                name.Equals("ErrorViewModel", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            scanned++;
            int fileAdded = await ProcessModelFileAsync(file, ct);
            if (fileAdded > 0)
            {
                modified++;
                added += fileAdded;
            }
        }

        return new EnrichmentReport(scanned, modified, added);
    }

    private async Task<int> ProcessModelFileAsync(string filePath, CancellationToken ct)
    {
        string[] lines = await _fileSystem.ReadAllLinesAsync(filePath, ct);
        bool hasDataAnnotations = lines.Any(l => l.Trim() == DataAnnotationsUsing);
        var newLines = new List<string>(lines.Length + 8);
        int attributesAdded = 0;

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (!IsExcludedMember(line))
            {
                Match match = ScalarPropertyRegex().Match(line);
                if (match.Success)
                {
                    string typeName = match.Groups["type"].Value;
                    string propName = match.Groups["name"].Value;

                    if (!IsCollectionType(typeName) && !AlreadyHasDisplayAttribute(lines, i))
                    {
                        string spacedName = propName.Humanize(LetterCasing.Title);
                        if (!string.Equals(propName, spacedName, StringComparison.Ordinal))
                        {
                            string indent = match.Groups["indent"].Value;
                            newLines.Add($"{indent}[Display(Name = \"{spacedName}\")]");
                            attributesAdded++;
                        }
                    }
                }
            }

            newLines.Add(line);
        }

        if (attributesAdded == 0)
        {
            return 0;
        }

        if (!hasDataAnnotations)
        {
            int insertIndex = FindUsingInsertIndex(newLines);
            newLines.Insert(insertIndex, DataAnnotationsUsing);
        }

        await _fileSystem.WriteAllLinesAsync(filePath, newLines, ct);
        return attributesAdded;
    }

    private static bool IsExcludedMember(string line)
    {
        string trimmed = line.TrimStart();
        if (trimmed.StartsWith("//", StringComparison.Ordinal) ||
            trimmed.StartsWith("/*", StringComparison.Ordinal) ||
            trimmed.StartsWith("*", StringComparison.Ordinal))
        {
            return true;
        }

        return line.Contains(" virtual ", StringComparison.Ordinal) ||
               line.Contains(" static ", StringComparison.Ordinal) ||
               line.Contains(" const ", StringComparison.Ordinal);
    }

    private static bool IsCollectionType(string typeName) =>
        typeName.StartsWith("ICollection<", StringComparison.Ordinal) ||
        typeName.StartsWith("List<", StringComparison.Ordinal) ||
        typeName.StartsWith("HashSet<", StringComparison.Ordinal) ||
        typeName.StartsWith("IEnumerable<", StringComparison.Ordinal);

    private static bool AlreadyHasDisplayAttribute(string[] lines, int propertyLineIndex)
    {
        for (int j = propertyLineIndex - 1; j >= 0; j--)
        {
            string trimmed = lines[j].Trim();
            if (trimmed.Length == 0) continue;
            if (!trimmed.StartsWith('[')) break;
            if (trimmed.StartsWith("[Display(", StringComparison.Ordinal) ||
                trimmed.StartsWith("[DisplayAttribute(", StringComparison.Ordinal) ||
                trimmed.Contains("Display(Name", StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static int FindUsingInsertIndex(List<string> lines)
    {
        // Insert after leading comments, preprocessor directives (#nullable), and blank lines.
        for (int i = 0; i < lines.Count; i++)
        {
            string trimmed = lines[i].Trim();
            if (trimmed.Length == 0 ||
                trimmed.StartsWith("//", StringComparison.Ordinal) ||
                trimmed.StartsWith('#'))
            {
                continue;
            }
            return i;
        }
        return 0;
    }
}
