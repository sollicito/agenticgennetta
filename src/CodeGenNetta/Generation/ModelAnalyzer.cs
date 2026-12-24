using System.Text.RegularExpressions;
using CodeGenNetta.Infrastructure;

namespace CodeGenNetta.Generation;

public sealed record ModelInfo(
    string Name,
    string FilePath,
    IReadOnlyList<string> ScalarProperties,
    IReadOnlyList<string> NavigationProperties,
    bool HasKey,
    bool IsKeyless,
    bool IsContext,
    bool IsViewModel)
{
    public bool CanScaffoldCrud => !IsContext && !IsViewModel && !IsKeyless && HasKey;
}

public sealed record SchemaAnalysisReport(
    int TotalFiles,
    IReadOnlyList<ModelInfo> Entities,
    IReadOnlyList<ModelInfo> KeylessEntities,
    IReadOnlyList<string> Warnings);

public interface IModelAnalyzer
{
    Task<SchemaAnalysisReport> AnalyzeAsync(string modelsPath, string contextName, CancellationToken ct = default);
}

public sealed partial class ModelAnalyzer : IModelAnalyzer
{
    private readonly IFileSystem _fs;

    [GeneratedRegex(@"^\s*public\s+(?:(virtual|override|static|const|required)\s+)*([\w\?<>\[\],\.]+)\s+(\w+)\s*\{\s*get\s*;", RegexOptions.Compiled)]
    private static partial Regex PropertyRegex();

    [GeneratedRegex(@"modelBuilder\.Entity<(\w+)>\s*\(\s*\w+\s*=>\s*\{", RegexOptions.Compiled)]
    private static partial Regex EntityBlockStartRegex();

    public ModelAnalyzer(IFileSystem fs)
    {
        _fs = fs;
    }

    public async Task<SchemaAnalysisReport> AnalyzeAsync(string modelsPath, string contextName, CancellationToken ct = default)
    {
        if (!_fs.DirectoryExists(modelsPath))
        {
            return new SchemaAnalysisReport(0, [], [], [$"Models directory not found: '{modelsPath}'."]);
        }

        string[] files = _fs.GetFiles(modelsPath, "*.cs").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray();
        var keylessFromContext = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var keyedFromContext = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string contextFile = Path.Combine(modelsPath, $"{contextName}.cs");
        if (_fs.FileExists(contextFile))
        {
            string ctxContent = await _fs.ReadAllTextAsync(contextFile, ct);
            ParseContextKeyConfig(ctxContent, keyedFromContext, keylessFromContext);
        }

        var entities = new List<ModelInfo>();
        var keyless = new List<ModelInfo>();
        var warnings = new List<string>();

        foreach (string file in files)
        {
            string fileName = Path.GetFileName(file);
            if (fileName.EndsWith(".partial.cs", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string name = Path.GetFileNameWithoutExtension(file);
            bool isContext = name.Equals(contextName, StringComparison.OrdinalIgnoreCase);
            bool isViewModel = name.Equals("ErrorViewModel", StringComparison.OrdinalIgnoreCase);
            if (isContext || isViewModel)
            {
                continue;
            }

            string[] lines = await _fs.ReadAllLinesAsync(file, ct);
            var scalars = new List<string>();
            var navs = new List<string>();
            bool hasKeyAttr = false;
            bool hasKeylessAttr = false;
            bool pendingKeyAttr = false;

            foreach (string line in lines)
            {
                string trimmed = line.Trim();
                if (trimmed.StartsWith("[Keyless", StringComparison.Ordinal))
                {
                    hasKeylessAttr = true;
                }
                if (trimmed.StartsWith("[PrimaryKey(", StringComparison.Ordinal))
                {
                    hasKeyAttr = true;
                }
                if (trimmed.StartsWith("[Key]", StringComparison.Ordinal) || trimmed.StartsWith("[Key,", StringComparison.Ordinal))
                {
                    pendingKeyAttr = true;
                }

                Match match = PropertyRegex().Match(line);
                if (!match.Success)
                {
                    continue;
                }

                string modifiers = match.Groups[1].Value;
                string typeName = match.Groups[2].Value;
                string propName = match.Groups[3].Value;

                if (line.Contains(" static ", StringComparison.Ordinal) || line.Contains(" const ", StringComparison.Ordinal))
                {
                    pendingKeyAttr = false;
                    continue;
                }

                bool isVirtual = line.Contains(" virtual ", StringComparison.Ordinal) || modifiers == "virtual";
                bool isCollection = typeName.StartsWith("ICollection<", StringComparison.Ordinal) ||
                                    typeName.StartsWith("List<", StringComparison.Ordinal) ||
                                    typeName.StartsWith("HashSet<", StringComparison.Ordinal) ||
                                    typeName.StartsWith("IEnumerable<", StringComparison.Ordinal);

                if (isVirtual || isCollection)
                {
                    navs.Add(propName);
                }
                else
                {
                    scalars.Add(propName);
                    if (pendingKeyAttr ||
                        propName.Equals("Id", StringComparison.OrdinalIgnoreCase) ||
                        propName.Equals($"{name}Id", StringComparison.OrdinalIgnoreCase))
                    {
                        hasKeyAttr = true;
                    }
                }

                pendingKeyAttr = false;
            }

            bool isKeyless = hasKeylessAttr || keylessFromContext.Contains(name);
            bool hasKey = !isKeyless && (hasKeyAttr || keyedFromContext.Contains(name));

            var info = new ModelInfo(name, file, scalars, navs, hasKey, isKeyless, false, false);
            if (isKeyless || !hasKey)
            {
                keyless.Add(info);
                warnings.Add($"Entity '{name}' is keyless or lacks a detectable primary key; standard CRUD scaffolding should be skipped.");
            }
            else
            {
                entities.Add(info);
            }
        }

        return new SchemaAnalysisReport(files.Length, entities, keyless, warnings);
    }

    private static void ParseContextKeyConfig(string ctxContent, HashSet<string> keyed, HashSet<string> keyless)
    {
        foreach (Match match in EntityBlockStartRegex().Matches(ctxContent))
        {
            string entityName = match.Groups[1].Value;
            int bodyStart = match.Index + match.Length;
            int depth = 1;
            int i = bodyStart;
            char inQuote = '\0';

            while (i < ctxContent.Length && depth > 0)
            {
                char c = ctxContent[i];
                if (inQuote != '\0')
                {
                    if (c == '\\' && i + 1 < ctxContent.Length)
                    {
                        i += 2;
                        continue;
                    }
                    if (c == inQuote)
                    {
                        inQuote = '\0';
                    }
                }
                else if (c is '"' or '\'')
                {
                    inQuote = c;
                }
                else if (c == '{')
                {
                    depth++;
                }
                else if (c == '}')
                {
                    depth--;
                }
                i++;
            }

            if (depth != 0) continue;
            string block = ctxContent[bodyStart..(i - 1)];
            if (block.Contains(".HasNoKey(", StringComparison.Ordinal))
            {
                keyless.Add(entityName);
            }
            else if (block.Contains(".HasKey(", StringComparison.Ordinal))
            {
                keyed.Add(entityName);
            }
        }
    }
}
