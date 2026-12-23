using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FamilyCoordinationApp.Services;

/// <summary>
/// Turns the text a recipe page publishes in its schema.org data into the text a recipe stores: HTML codes
/// (<c>&amp;#39;</c>) and tags become plain text, and the steps become Markdown, in the page's order, with a bold
/// heading for each section the page groups them in.
/// </summary>
internal static partial class RecipePageText
{
    // Pages nest steps one or two levels deep (recipe, section, step). The limit only stops a hostile page.
    private const int MaxDepth = 8;

    /// <summary>One line of the method: a section's heading, or a step.</summary>
    private readonly record struct Line(string Text, bool IsHeading);

    /// <summary>
    /// The text without HTML codes or tags, or null when nothing is left. A paragraph, list item or line break in the
    /// HTML starts a new line; line breaks the page wrote as text are kept.
    /// </summary>
    public static string? Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var plain = AnyTag.Replace(LineTag().Replace(HiddenElement.Replace(Decode(text), " "), "\n"), "");
        var lines = plain.ReplaceLineEndings("\n").Split('\n').Select(line => Spaces().Replace(line, " ").Trim());
        var result = BlankLines().Replace(string.Join('\n', lines), "\n\n").Trim();
        return result.Length > 0 ? result : null;
    }

    /// <summary>
    /// The clean text in at most <paramref name="maxLength"/> characters, because a save refuses a longer one: whole
    /// sentences when they fill at least half of it, else whole words and an ellipsis.
    /// </summary>
    public static string? CleanToFit(string? text, int maxLength)
    {
        var clean = Clean(text);
        if (clean is null || clean.Length <= maxLength) return clean;

        var sentences = SentenceEnd().Matches(clean[..(maxLength + 1)]);
        if (sentences.Count > 0 && sentences[^1].Index >= maxLength / 2) return clean[..(sentences[^1].Index + 1)];

        var space = clean.LastIndexOfAny([' ', '\n'], maxLength - 1);
        return clean[..(space > 0 ? space : maxLength - 1)].TrimEnd() + "…";
    }

    /// <summary>The same text on one line, for a name.</summary>
    public static string? CleanLine(string? text) => Clean(text) is { } clean ? AnySpace().Replace(clean, " ") : null;

    /// <summary>
    /// schema.org <c>recipeInstructions</c> as Markdown, or null when the page gives no steps. It can be a text, a
    /// step, or a list of texts, steps, sections holding steps, and further lists.
    /// </summary>
    public static string? Instructions(object? recipeInstructions)
    {
        switch (recipeInstructions)
        {
            case string text:
                return WholeMethod(text);
            case JsonElement { ValueKind: JsonValueKind.String } element:
                return WholeMethod(element.GetString());
            case JsonElement element:
                var lines = new List<Line>();
                Collect(element, lines, 0);
                return ToMarkdown(lines);
            default:
                return null;
        }
    }

    /// <summary>Whether a JSON-LD <c>@type</c> (a name, a schema.org address, or a list of them) names this type.</summary>
    public static bool SchemaTypeIs(JsonElement value, string type) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()!.Split('/', '#', ':')[^1].Trim().Equals(type, StringComparison.OrdinalIgnoreCase),
        JsonValueKind.Array => value.EnumerateArray().Any(item => item.ValueKind == JsonValueKind.String && SchemaTypeIs(item, type)),
        _ => false
    };

    // Twice, because some pages encode a text that is already encoded: "&amp;#39;".
    private static string Decode(string text) => WebUtility.HtmlDecode(WebUtility.HtmlDecode(text));

    /// <summary>A method written as one text. Paragraphs that were HTML stay paragraphs; HTML list items get numbers.</summary>
    private static string? WholeMethod(string? text)
    {
        if (Clean(text) is not { } clean) return null;
        var html = Decode(text!);
        if (!LineTag().IsMatch(html)) return clean;

        var lines = NonEmptyLines(clean);
        return ListItemTag().IsMatch(html)
            ? ToMarkdown(lines.Select(line => new Line(line, IsHeading: false)).ToList())
            : string.Join("\n\n", lines);
    }

    private static void Collect(JsonElement node, List<Line> lines, int depth)
    {
        if (depth > MaxDepth) return;

        switch (node.ValueKind)
        {
            case JsonValueKind.Array:
                foreach (var item in node.EnumerateArray()) Collect(item, lines, depth + 1);
                return;
            case JsonValueKind.String:
                AddStep(node.GetString(), lines);
                return;
            case JsonValueKind.Object:
                break;
            default:
                return;
        }

        var name = Text(node, "name");
        var text = Text(node, "text");
        var isSection = node.TryGetProperty("@type", out var type) && SchemaTypeIs(type, "HowToSection");

        // A step's own text wins over the directions listed under it, which repeat it. A section's list wins.
        if ((isSection || text is null) && TryGetChildren(node, out var children))
        {
            var start = lines.Count;
            AddHeading(name, lines);
            var firstStep = lines.Count;
            Collect(children, lines, depth + 1);
            if (lines.Count > firstStep) return;
            lines.RemoveRange(start, lines.Count - start);
        }

        if (text is not null)
        {
            if (isSection) AddHeading(name, lines);
            AddStep(text, lines);
        }
        else if (node.TryGetProperty("item", out var wrapped) && wrapped.ValueKind == JsonValueKind.Object)
        {
            Collect(wrapped, lines, depth + 1); // A ListItem wraps the step it stands for.
        }
        else
        {
            AddStep(name, lines);
        }
    }

    private static void AddHeading(string? name, List<Line> lines)
    {
        // An asterisk would end the bold text early.
        if (CleanLine(name)?.Replace("*", "").Trim() is { Length: > 0 } heading)
            lines.Add(new Line(heading, IsHeading: true));
    }

    private static void AddStep(string? text, List<Line> lines)
    {
        if (Clean(text) is { } step) lines.Add(new Line(step, IsHeading: false));
    }

    private static string? ToMarkdown(List<Line> lines)
    {
        // The whole method in a single "step": each of its lines is a step.
        if (lines.Count(line => !line.IsHeading) == 1)
            lines = lines.SelectMany(line => NonEmptyLines(line.Text).Select(text => line with { Text = text })).ToList();

        var result = new List<string>();
        var number = 1;
        var total = 1; // some pages number on through their sections
        foreach (var line in lines)
        {
            if (line.IsHeading)
            {
                result.Add($"**{line.Text}**");
                number = 1;
                continue;
            }

            // On one line, because a blank line inside a step would end the Markdown list.
            var step = AnySpace().Replace(line.Text, " ");
            // Some pages number the steps themselves, which would read "1. 1. Heat the oil".
            var own = OwnNumber().Match(step);
            if (own.Success && (own.Groups[1].Value == number.ToString() || own.Groups[1].Value == total.ToString()))
                step = step[own.Length..];
            if (step.Length == 0) continue;
            result.Add($"{number++}. {step}");
            total++;
        }
        return result.Count > 0 ? string.Join("\n\n", result) : null;
    }

    private static List<string> NonEmptyLines(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    // Some pages write "ItemListElement".
    private static bool TryGetChildren(JsonElement node, out JsonElement children) =>
        node.TryGetProperty("itemListElement", out children) || node.TryGetProperty("ItemListElement", out children);

    private static string? Text(JsonElement node, string property) =>
        node.TryGetProperty(property, out var value)
        && value.ValueKind == JsonValueKind.String
        && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()
            : null;

    // These two look ahead for an end that a hostile page never writes. NonBacktracking reads the text once however
    // often the start repeats; the default engine took over 50 s on 1 MB of "<style>".
    private const RegexOptions Unclosed =
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    private static readonly Regex HiddenElement =
        new(@"<script\b[^>]*>.*?</script\s*>|<style\b[^>]*>.*?</style\s*>", Unclosed);

    // A letter must follow the bracket, so "simmer at < 90 °C" stays text.
    private static readonly Regex AnyTag = new(@"</?[a-z][^<>]*>|<!--.*?-->", Unclosed);

    // [^<>] and not [^>], with which 1 MB of unclosed "<p " took 15 s.
    [GeneratedRegex(@"</?(?:p|br|li|ul|ol|div|h[1-6])\b[^<>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex LineTag();

    [GeneratedRegex(@"<li\b", RegexOptions.IgnoreCase)]
    private static partial Regex ListItemTag();

    [GeneratedRegex(@"[^\S\n]+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\s+")]
    private static partial Regex AnySpace();

    [GeneratedRegex(@"[.!?](?=\s)")]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex BlankLines();

    [GeneratedRegex(@"^(?:step\s+)?(\d{1,2})[.):]\s+", RegexOptions.IgnoreCase)]
    private static partial Regex OwnNumber();
}
