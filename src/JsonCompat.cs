using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;

// Keeps the existing public data formats readable while the desktop shell is ported to .NET 10.
namespace System.Web.Script.Serialization;

internal sealed class JavaScriptSerializer
{
    public int MaxJsonLength { get; set; } = 2_097_152;
    public int RecursionLimit { get; set; } = 64;

    static JsonSerializerOptions Options(int depth) => new()
    {
        IncludeFields = true,
        MaxDepth = Math.Clamp(depth, 1, 256),
        PropertyNameCaseInsensitive = false
    };

    public string Serialize(object? value)
    {
        string json = JsonSerializer.Serialize(value, Options(RecursionLimit));
        CheckLength(json);
        return json;
    }

    public object? DeserializeObject(string input)
    {
        CheckLength(input);
        using JsonDocument document = JsonDocument.Parse(input, new JsonDocumentOptions { MaxDepth = Math.Clamp(RecursionLimit, 1, 256) });
        return Convert(document.RootElement);
    }

    public T? Deserialize<T>(string input)
    {
        CheckLength(input);
        return JsonSerializer.Deserialize<T>(input, Options(RecursionLimit));
    }

    void CheckLength(string text)
    {
        if (text == null) throw new ArgumentNullException(nameof(text));
        if (MaxJsonLength < 1 || text.Length > MaxJsonLength) throw new ArgumentException("JSON exceeds the configured size limit.");
    }

    static object? Convert(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var dictionary = new Dictionary<string, object?>(StringComparer.Ordinal);
                foreach (JsonProperty property in element.EnumerateObject()) dictionary[property.Name] = Convert(property.Value);
                return dictionary;
            case JsonValueKind.Array:
                var values = new List<object?>();
                foreach (JsonElement item in element.EnumerateArray()) values.Add(Convert(item));
                return values.ToArray();
            case JsonValueKind.String: return element.GetString();
            case JsonValueKind.Number:
                if (element.TryGetInt32(out int intValue)) return intValue;
                if (element.TryGetInt64(out long longValue)) return longValue;
                return element.GetDouble();
            case JsonValueKind.True: return true;
            case JsonValueKind.False: return false;
            case JsonValueKind.Null: return null;
            default: throw new ArgumentException("Unsupported JSON value.");
        }
    }
}
