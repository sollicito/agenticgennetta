using System.Text.Json;
using System.Text.RegularExpressions;

namespace CodeGenNetta.Tools;

public static class ToolArgumentValidator
{
    public static List<string> Validate(JsonElement schema, JsonElement value, string path = "$")
    {
        var errors = new List<string>();
        if (schema.ValueKind != JsonValueKind.Object)
        {
            return errors;
        }

        if (schema.TryGetProperty("type", out JsonElement typeEl) && typeEl.ValueKind == JsonValueKind.String)
        {
            string expected = typeEl.GetString()!;
            if (!MatchesType(expected, value))
            {
                errors.Add($"{path}: expected type '{expected}', got '{value.ValueKind.ToString().ToLowerInvariant()}'.");
                return errors;
            }
        }

        if (schema.TryGetProperty("enum", out JsonElement enumEl) && enumEl.ValueKind == JsonValueKind.Array)
        {
            string raw = value.GetRawText();
            bool matched = enumEl.EnumerateArray().Any(e => e.GetRawText() == raw);
            if (!matched)
            {
                string allowed = string.Join(", ", enumEl.EnumerateArray().Select(e => e.GetRawText()));
                errors.Add($"{path}: value {raw} is not in allowed enum [{allowed}].");
            }
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            string str = value.GetString() ?? string.Empty;
            if (schema.TryGetProperty("minLength", out JsonElement minL) && minL.TryGetInt32(out int minLen) && str.Length < minLen)
                errors.Add($"{path}: string length {str.Length} is less than minLength {minLen}.");
            if (schema.TryGetProperty("maxLength", out JsonElement maxL) && maxL.TryGetInt32(out int maxLen) && str.Length > maxLen)
                errors.Add($"{path}: string length {str.Length} exceeds maxLength {maxLen}.");
            if (schema.TryGetProperty("pattern", out JsonElement patEl) && patEl.ValueKind == JsonValueKind.String)
            {
                string pattern = patEl.GetString()!;
                if (!Regex.IsMatch(str, pattern, RegexOptions.None, TimeSpan.FromSeconds(1)))
                    errors.Add($"{path}: string does not match required pattern '{pattern}'.");
            }
        }
        else if (value.ValueKind == JsonValueKind.Number)
        {
            double num = value.GetDouble();
            if (schema.TryGetProperty("minimum", out JsonElement minEl) && minEl.TryGetDouble(out double min) && num < min)
                errors.Add($"{path}: value {num} is less than minimum {min}.");
            if (schema.TryGetProperty("maximum", out JsonElement maxEl) && maxEl.TryGetDouble(out double max) && num > max)
                errors.Add($"{path}: value {num} exceeds maximum {max}.");
        }
        else if (value.ValueKind == JsonValueKind.Object)
        {
            if (schema.TryGetProperty("required", out JsonElement reqEl) && reqEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement r in reqEl.EnumerateArray())
                {
                    string propName = r.GetString()!;
                    if (!value.TryGetProperty(propName, out JsonElement propVal) || propVal.ValueKind == JsonValueKind.Null)
                    {
                        errors.Add($"{path}: missing required property '{propName}'.");
                    }
                }
            }

            bool hasProps = schema.TryGetProperty("properties", out JsonElement propsEl) && propsEl.ValueKind == JsonValueKind.Object;
            bool forbidAdditional = schema.TryGetProperty("additionalProperties", out JsonElement addEl) && addEl.ValueKind == JsonValueKind.False;

            foreach (JsonProperty prop in value.EnumerateObject())
            {
                if (hasProps && propsEl.TryGetProperty(prop.Name, out JsonElement propSchema))
                {
                    errors.AddRange(Validate(propSchema, prop.Value, $"{path}.{prop.Name}"));
                }
                else if (forbidAdditional)
                {
                    errors.Add($"{path}: unexpected property '{prop.Name}'.");
                }
            }
        }
        else if (value.ValueKind == JsonValueKind.Array && schema.TryGetProperty("items", out JsonElement itemSchema))
        {
            int idx = 0;
            foreach (JsonElement item in value.EnumerateArray())
            {
                errors.AddRange(Validate(itemSchema, item, $"{path}[{idx++}]"));
            }
        }

        return errors;
    }

    private static bool MatchesType(string expected, JsonElement value) => expected switch
    {
        "object" => value.ValueKind == JsonValueKind.Object,
        "array" => value.ValueKind == JsonValueKind.Array,
        "string" => value.ValueKind == JsonValueKind.String,
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "number" => value.ValueKind == JsonValueKind.Number,
        "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
        "null" => value.ValueKind == JsonValueKind.Null,
        _ => true
    };

    public static JsonElement ParseSchema(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }
}
