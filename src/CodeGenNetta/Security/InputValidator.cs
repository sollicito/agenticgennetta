using System.Text.RegularExpressions;

namespace CodeGenNetta.Security;

public static partial class InputValidator
{
    private static readonly HashSet<string> CSharpKeywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
        "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else",
        "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for",
        "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock",
        "long", "namespace", "new", "null", "object", "operator", "out", "override", "params",
        "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short",
        "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true",
        "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using", "virtual",
        "void", "volatile", "while"
    };

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$", RegexOptions.Compiled)]
    private static partial Regex SolutionNameRegex();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled)]
    private static partial Regex IdentifierRegex();

    [GeneratedRegex(@"^([A-Za-z_][A-Za-z0-9_]*\.)?[A-Za-z_][A-Za-z0-9_ ]*$", RegexOptions.Compiled)]
    private static partial Regex TableNameRegex();

    [GeneratedRegex("""(?:^|;)\s*([^=;]+?)\s*=\s*("(?:""|[^"])*"|'(?:''|[^'])*'|[^;]*)""", RegexOptions.Compiled)]
    private static partial Regex ConnectionPairRegex();

    [GeneratedRegex(@"[^A-Za-z0-9]+", RegexOptions.Compiled)]
    private static partial Regex NonAlphanumericRegex();

    public static void ValidateSolutionName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100 || !SolutionNameRegex().IsMatch(name))
        {
            throw new ArgumentException(
                $"Invalid solution/project name '{name}'. Must be a valid dot-separated C# identifier (letters, digits, underscores; max 100 chars).",
                nameof(name));
        }

        foreach (string segment in name.Split('.'))
        {
            if (CSharpKeywords.Contains(segment))
            {
                throw new ArgumentException($"Solution name segment '{segment}' is a reserved C# keyword.", nameof(name));
            }
        }
    }

    public static void ValidateModelName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128 || !IdentifierRegex().IsMatch(name) || CSharpKeywords.Contains(name))
        {
            throw new ArgumentException($"Invalid model/identifier name '{name}'.", nameof(name));
        }
    }

    private static readonly HashSet<string> ReservedSystemDatabases = new(StringComparer.OrdinalIgnoreCase)
    {
        "master", "model", "msdb", "tempdb"
    };

    public static void ValidateDatabaseName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 120 || !IdentifierRegex().IsMatch(name))
        {
            throw new ArgumentException(
                $"Invalid target database name '{name}'. Must start with a letter or underscore and contain only letters, digits, and underscores (max 120 chars).",
                nameof(name));
        }

        if (ReservedSystemDatabases.Contains(name))
        {
            throw new ArgumentException($"Target database name '{name}' cannot be a SQL Server system database.", nameof(name));
        }
    }

    public static void ValidateTableName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128 || !TableNameRegex().IsMatch(name))
        {
            throw new ArgumentException($"Invalid table name '{name}'.", nameof(name));
        }
    }

    public static string NormalizeConnectionString(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new ArgumentException("Connection string cannot be empty.", nameof(connectionString));
        }

        if (connectionString.Contains('\0') || connectionString.Contains('\r') || connectionString.Contains('\n'))
        {
            throw new ArgumentException("Connection string cannot contain null or newline characters.", nameof(connectionString));
        }

        // Handle double-escaped server instance separators pasted from C# string literals
        string normalized = connectionString.Trim().Replace("\\\\", "\\");
        if (!normalized.Contains('='))
        {
            throw new ArgumentException("Connection string must contain key=value pairs (e.g. Server=...;Database=...;).", nameof(connectionString));
        }

        List<string> databases = GetDistinctConnectionValues(normalized, IsDatabaseKey);
        if (databases.Count > 1)
        {
            throw new ArgumentException(
                $"Connection string contains multiple Database entries ({string.Join(", ", databases)}). Clear the field and enter a single connection string.",
                nameof(connectionString));
        }

        List<string> servers = GetDistinctConnectionValues(normalized, IsServerKey);
        if (servers.Count > 1)
        {
            throw new ArgumentException(
                $"Connection string contains multiple Server entries ({string.Join(", ", servers)}). Clear the field and enter a single connection string.",
                nameof(connectionString));
        }

        return normalized;
    }

    public static string ExtractDatabaseName(string connectionString) =>
        ExtractLastConnectionValue(connectionString, IsDatabaseKey) ?? "unknown";

    public static string ExtractServerName(string connectionString) =>
        ExtractLastConnectionValue(connectionString, IsServerKey) ?? "unknown";

    public static string SuggestSolutionName(string? databaseName)
    {
        if (string.IsNullOrWhiteSpace(databaseName) ||
            databaseName.Equals("unknown", StringComparison.OrdinalIgnoreCase))
        {
            return "GeneratedApp";
        }

        string[] parts = NonAlphanumericRegex().Split(databaseName.Trim());
        var sb = new System.Text.StringBuilder();
        foreach (string part in parts)
        {
            if (part.Length == 0) continue;
            sb.Append(char.ToUpperInvariant(part[0]));
            if (part.Length > 1) sb.Append(part[1..]);
        }

        if (sb.Length == 0)
        {
            return "GeneratedApp";
        }

        if (char.IsDigit(sb[0]))
        {
            sb.Insert(0, "Db");
        }

        string candidate = sb.ToString();
        if (candidate.Length > 90)
        {
            candidate = candidate[..90];
        }

        if (!(candidate.Length > 3 && candidate.EndsWith("App", StringComparison.OrdinalIgnoreCase)))
        {
            candidate += "App";
        }

        return CSharpKeywords.Contains(candidate) ? "GeneratedApp" : candidate;
    }

    private static bool IsDatabaseKey(string normalizedKey) =>
        normalizedKey.Equals("Database", StringComparison.OrdinalIgnoreCase) ||
        normalizedKey.Equals("Initial Catalog", StringComparison.OrdinalIgnoreCase);

    private static bool IsServerKey(string normalizedKey) =>
        normalizedKey.Equals("Server", StringComparison.OrdinalIgnoreCase) ||
        normalizedKey.Equals("Data Source", StringComparison.OrdinalIgnoreCase) ||
        normalizedKey.Equals("Addr", StringComparison.OrdinalIgnoreCase) ||
        normalizedKey.Equals("Address", StringComparison.OrdinalIgnoreCase) ||
        normalizedKey.Equals("Network Address", StringComparison.OrdinalIgnoreCase);

    private static List<string> GetDistinctConnectionValues(string connectionString, Func<string, bool> keyPredicate)
    {
        var values = new List<string>();
        foreach ((string key, string value) in ParseConnectionPairs(connectionString))
        {
            if (keyPredicate(key) && !values.Contains(value, StringComparer.OrdinalIgnoreCase))
            {
                values.Add(value);
            }
        }

        return values;
    }

    private static string? ExtractLastConnectionValue(string connectionString, Func<string, bool> keyPredicate)
    {
        string? last = null;
        foreach ((string key, string value) in ParseConnectionPairs(connectionString))
        {
            if (keyPredicate(key))
            {
                last = value;
            }
        }

        return last;
    }

    private static IEnumerable<(string Key, string Value)> ParseConnectionPairs(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            yield break;
        }

        foreach (Match match in ConnectionPairRegex().Matches(connectionString))
        {
            string key = string.Join(' ', match.Groups[1].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            string value = UnquoteConnectionValue(match.Groups[2].Value);
            if (key.Length > 0 && value.Length > 0)
            {
                yield return (key, value);
            }
        }
    }

    private static string UnquoteConnectionValue(string raw)
    {
        string trimmed = raw.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
        {
            return trimmed[1..^1].Replace("\"\"", "\"");
        }

        if (trimmed.Length >= 2 && trimmed[0] == '\'' && trimmed[^1] == '\'')
        {
            return trimmed[1..^1].Replace("''", "'");
        }

        return trimmed;
    }
}
