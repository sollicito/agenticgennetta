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

    [GeneratedRegex(@"(?i)(?:Database|Initial\s+Catalog)\s*=\s*([^;]+)", RegexOptions.Compiled)]
    private static partial Regex DatabaseNameRegex();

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

        return normalized;
    }

    public static string ExtractDatabaseName(string connectionString)
    {
        Match match = DatabaseNameRegex().Match(connectionString);
        return match.Success ? match.Groups[1].Value.Trim() : "unknown";
    }
}
