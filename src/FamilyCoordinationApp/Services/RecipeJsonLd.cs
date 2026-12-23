using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FamilyCoordinationApp.Models.SchemaOrg;

namespace FamilyCoordinationApp.Services;

/// <summary>Reads the schema.org recipes out of one JSON-LD script, forgiving the mistakes recipe sites make in it.</summary>
internal static class RecipeJsonLd
{
    // Recipes sit at the top, in an array or @graph, or inside the page or article that is about them.
    private const int MaxDepth = 6;
    private static readonly string[] Containers = ["@graph", "mainEntity", "mainEntityOfPage"];

    private static readonly JsonDocumentOptions Lenient = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals,
        PropertyNameCaseInsensitive = true,
        // An element is read again from its own text, so what Lenient let through must pass here too.
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip
    };

    /// <summary>Every recipe in the script, in its order.</summary>
    /// <exception cref="JsonException">The script is not JSON, even after <see cref="Repair"/>.</exception>
    public static List<RecipeSchema> Read(string json)
    {
        var recipes = new List<RecipeSchema>();
        using var document = Parse(json);
        Collect(document.RootElement, recipes, 0);
        return recipes;
    }

    private static JsonDocument Parse(string json)
    {
        try
        {
            return JsonDocument.Parse(json, Lenient);
        }
        catch (JsonException)
        {
            return JsonDocument.Parse(Repair(json), Lenient);
        }
    }

    private static void Collect(JsonElement element, List<RecipeSchema> recipes, int depth)
    {
        if (depth > MaxDepth) return;

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray()) Collect(item, recipes, depth + 1);
            return;
        }
        if (element.ValueKind != JsonValueKind.Object) return;

        if (element.TryGetProperty("@type", out var type) && RecipePageText.SchemaTypeIs(type, "Recipe"))
        {
            var recipe = element.Deserialize<RecipeSchema>(JsonOptions)!;
            if (recipe.RecipeIngredient is not { Length: > 0 }) recipe.RecipeIngredient = recipe.Ingredients;
            recipes.Add(recipe);
            return;
        }
        foreach (var container in Containers)
        {
            if (element.TryGetProperty(container, out var inner)) Collect(inner, recipes, depth + 1);
        }
    }

    /// <summary>
    /// The JSON value in the script without the mistakes that make it invalid: a line break or tab typed inside a
    /// text, <c>\'</c>, and anything around the value, such as a CDATA wrapper or a closing semicolon.
    /// </summary>
    private static string Repair(string json)
    {
        const string cdata = "<![CDATA[";
        var wrapper = json.IndexOf(cdata, StringComparison.Ordinal);
        var start = json.IndexOfAny(['{', '['], wrapper < 0 ? 0 : wrapper + cdata.Length);
        if (start < 0) return json;

        var result = new StringBuilder(json.Length);
        var inText = false;
        var depth = 0;
        for (var i = start; i < json.Length; i++)
        {
            var c = json[i];
            if (!inText)
            {
                result.Append(c);
                if (c == '"') inText = true;
                else if (c is '{' or '[') depth++;
                else if (c is '}' or ']' && --depth == 0) break;
            }
            else if (c == '\\' && i + 1 < json.Length)
            {
                var escaped = json[++i];
                if (escaped != '\'') result.Append('\\');
                result.Append(escaped);
            }
            else if (c < ' ')
            {
                result.Append(c == '\n' ? "\\n" : " ");
            }
            else
            {
                result.Append(c);
                if (c == '"') inText = false;
            }
        }
        return result.ToString();
    }
}

/// <summary>
/// Reads a text that a page may publish as another type: a number becomes its digits, a list its first text, and
/// anything else (<c>"description": false</c>) no text, so one odd field never costs the whole recipe.
/// </summary>
internal sealed class LenientTextConverter : JsonConverter<string?>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        return Texts(document.RootElement).FirstOrDefault();
    }

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);

    internal static List<string> Texts(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => [value.GetString()!],
        JsonValueKind.Number => [value.GetRawText()],
        JsonValueKind.Array => value.EnumerateArray().SelectMany(Texts).ToList(),
        _ => []
    };
}

/// <summary>Reads a list of texts that a page may publish as a single text with a line for each entry.</summary>
internal sealed class LenientTextListConverter : JsonConverter<string[]?>
{
    public override string[]? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        return root.ValueKind == JsonValueKind.String
            ? root.GetString()!.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : LenientTextConverter.Texts(root).ToArray();
    }

    public override void Write(Utf8JsonWriter writer, string[]? value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var item in value ?? []) writer.WriteStringValue(item);
        writer.WriteEndArray();
    }
}
