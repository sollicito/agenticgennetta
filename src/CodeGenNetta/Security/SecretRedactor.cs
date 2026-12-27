using System.Text.RegularExpressions;

namespace CodeGenNetta.Security;

public static partial class SecretRedactor
{
    public const string Redacted = "***REDACTED***";

    [GeneratedRegex(
        @"(?i)\b(Password|Pwd|User\s*ID|UID|Access\s*Token|SharedAccessKey|AccountKey|Secret|ApiKey)\s*=\s*([^;""'\r\n]+)",
        RegexOptions.Compiled)]
    private static partial Regex ConnectionStringSecretRegex();

    [GeneratedRegex(
        @"(?i)(Bearer\s+)[A-Za-z0-9\-._~+/]+=*",
        RegexOptions.Compiled)]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(
        @"(?i)((?:api[_-]?key|x-goog-api-key|x-api-key|authorization)[""']?\s*[:=]\s*[""']?)(?!\*\*\*REDACTED\*\*\*)([A-Za-z0-9\-._~+/]{8,})",
        RegexOptions.Compiled)]
    private static partial Regex ApiKeyRegex();

    [GeneratedRegex(
        @"\b(AIza[0-9A-Za-z\-_]{20,}|sk-ant-[A-Za-z0-9\-_]{16,}|sk-[A-Za-z0-9\-_]{16,})\b",
        RegexOptions.Compiled)]
    private static partial Regex KnownKeyPrefixRegex();

    public static string Redact(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        string result = ConnectionStringSecretRegex().Replace(input, $"$1={Redacted}");
        result = BearerTokenRegex().Replace(result, $"$1{Redacted}");
        result = ApiKeyRegex().Replace(result, $"$1{Redacted}");
        result = KnownKeyPrefixRegex().Replace(result, Redacted);
        return result;
    }

    public static string RedactArguments(string command, IReadOnlyList<string> arguments)
    {
        if (arguments.Count == 0)
        {
            return command;
        }

        IEnumerable<string> sanitized = arguments.Select(a =>
        {
            string clean = Redact(a);
            return clean.Contains(' ') ? $"\"{clean}\"" : clean;
        });
        return $"{command} {string.Join(' ', sanitized)}";
    }
}
