using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using FamilyCoordinationApp.Services.Interfaces;

namespace FamilyCoordinationApp.Services;

public class ParsedIngredient
{
    public decimal? Quantity { get; set; }
    public string? Unit { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Notes { get; set; }

    /// <summary>
    /// Returns true if the ingredient name is not empty. A complete parse includes at minimum a name.
    /// </summary>
    public bool IsComplete => !string.IsNullOrWhiteSpace(Name);
}

/// <summary>
/// Reads one line of a recipe ("1 1/2–2 cups boneless, skinless chicken, diced (about 1 lb)") left to right: amount, unit,
/// name, notes. The amount is read before any comma is cut, because a comma can be part of it ("1,000 g") or follow it
/// ("1, 14 oz can"). A line it cannot read keeps its whole text as the name, so nothing on the page is lost.
/// </summary>
public partial class IngredientParser : IIngredientParser
{
    // What a recipe may write, and after "=" the unit stored for it. One with no "=" is stored as written.
    private static readonly Dictionary<string, string?> Units = new[]
    {
        // Volume - US
        "cup", "cups", "c=cup", "tbsp", "tablespoon", "tablespoons", "tbsps=tbsp", "tbs=tbsp", "tbl=tbsp", "tb=tbsp",
        "tsp", "teaspoon", "teaspoons", "tsps=tsp",
        "fl oz", "fl ounce=fl oz", "fl ounces=fl oz", "fluid oz=fl oz", "fluid ounce=fl oz", "fluid ounces=fl oz",
        "pint", "pints", "pt=pint", "quart", "quarts", "qt=quart", "qts=quarts", "gallon", "gallons", "gal=gallon",
        // Volume - Metric
        "ml", "milliliter=ml", "milliliters=ml", "millilitre=ml", "millilitres=ml", "dl", "cl",
        "l", "liter", "liters", "litre=liter", "litres=liters",
        // Weight - US
        "oz", "ounce", "ounces", "ozs=oz", "lb", "lbs", "pound", "pounds",
        // Weight - Metric
        "g", "gram", "grams", "gm=g", "gms=g", "gr=g", "kg", "kgs=kg", "kilogram", "kilograms",
        // Count
        "each", "whole", "piece", "pieces", "clove", "cloves", "can", "cans", "package", "packages", "pkg=package",
        "bunch", "bunches", "pinch", "pinches", "dash", "dashes", "slice", "slices", "stick", "sticks", "sprig", "sprigs",
        "stalk", "stalks", "head", "heads", "handful", "handfuls"
    }.Select(e => e.Split('=')).ToDictionary(e => e[0], e => e.ElementAtOrDefault(1), StringComparer.OrdinalIgnoreCase);

    // A comma after nothing but these does not end the name: "boneless, skinless chicken thighs".
    private static readonly HashSet<string> Descriptors = new(StringComparer.OrdinalIgnoreCase)
    {
        "boneless", "skinless", "bone-in", "skin-on", "fresh", "freshly", "frozen", "hot", "cold", "warm", "cooked",
        "uncooked", "raw", "dried", "dry", "ripe", "small", "medium", "medium-size", "medium-sized", "large",
        "extra-large", "jumbo", "thin", "thinly", "thick", "thickly", "peeled", "unpeeled", "shelled", "toasted",
        "roasted", "seeded", "seedless", "pitted", "drained", "salted", "unsalted", "sweetened", "unsweetened",
        "low-sodium", "low-fat", "fat-free", "lean", "plain", "organic", "firm", "crisp", "tender", "finely", "coarsely",
        "roughly", "chopped", "sliced", "diced", "minced", "grated", "shredded", "crushed", "ground", "whole",
        "good-quality", "imported", "cored", "stale", "stemmed", "trimmed", "tightly", "packed", "very"
    };

    private static readonly Dictionary<char, string> UnicodeFractions = new()
    {
        { '¼', "1/4" }, { '½', "1/2" }, { '¾', "3/4" },
        { '⅐', "1/7" }, { '⅑', "1/9" }, { '⅒', "1/10" },
        { '⅓', "1/3" }, { '⅔', "2/3" },
        { '⅕', "1/5" }, { '⅖', "2/5" }, { '⅗', "3/5" }, { '⅘', "4/5" },
        { '⅙', "1/6" }, { '⅚', "5/6" },
        { '⅛', "1/8" }, { '⅜', "3/8" }, { '⅝', "5/8" }, { '⅞', "7/8" }
    };

    // Not an amount: a size ("14-ounce", "14- ounce", "7- to 8-pound", 2"), a percentage ("2%"), or the start of something longer.
    private const string NumberEnd =
        @"(?![\d%""\u201D\u2033]|[.,/]\d|-[A-Za-z]|-\s+(?:to|or)\s|\s*-\s*(?:ounces?|oz|inch|inches|pounds?|lbs?|grams?|g|ml|cups?)\b)";

    // 1 1/2, 2-1/2, 1 and 1/3, 1/2, 1,000, 1.5, 0.33333334326744, 1,5, .5, 3
    private const string Number =
        @"(?:(?<int>\d+)(?:\s+(?:and\s+)?|\s*-\s*))?(?<num>\d+)/(?<den>\d+)" + NumberEnd +
        @"|(?<thousands>\d{1,3}(?:,\d{3})+)" + NumberEnd +
        @"|(?<decimal>\d*\.\d+|\d*,\d{1,3}|\d+)" + NumberEnd;

    [GeneratedRegex(@"\G(?:" + Number + ")")]
    private static partial Regex NumberPattern();

    [GeneratedRegex(@"\G(?:\s*-\s*|\s+(?:to|or)\s+)", RegexOptions.IgnoreCase)]
    private static partial Regex RangePattern();

    // What follows the first number of "1 - 14 oz can": a dash, then the size of one package or piece.
    [GeneratedRegex(@"\G(?<dash>\s*-\s*)(?<size>\d+(?:\.\d+)?)(?<hyphen>\s*-)?\s*(?<unit>oz|ounces?|pounds?|lbs?|g|grams?|kg|ml|inch(?:es)?)\b\.?(?:\s+(?<box>can|tin|jar|bottle|package|pkg|packet|pack|bag|carton|container|tub|tube|pouch|envelope|block|box)(?<many>e?s)?\b)?", RegexOptions.IgnoreCase)]
    private static partial Regex SizeAfterDashPattern();

    [GeneratedRegex(@"\G\s*(?<unit>fl(?:uid)?\.?\s+(?:oz|ounces?)|[A-Za-z]+)\b\.?(?!-)", RegexOptions.IgnoreCase)]
    private static partial Regex UnitPattern();

    [GeneratedRegex(@"\G\s*(?<word>heaping|heaped|level|scant|generous|rounded)\s+", RegexOptions.IgnoreCase)]
    private static partial Regex MeasurePattern();

    [GeneratedRegex(@"\G(?:pinch|dash|handful|cups?|tablespoons?|teaspoons?)\s+\w", RegexOptions.IgnoreCase)]
    private static partial Regex BareMeasurePattern();

    [GeneratedRegex(@"\G[\s,]*(?:plus|minus|and|to|or|\+|-|/)\s*(?=[\d.])", RegexOptions.IgnoreCase)]
    private static partial Regex FurtherAmountPattern();

    [GeneratedRegex(@"^[\s\-*•·▢☐]*(?:(?<about>about|approximately|approx\.?|~)\s*(?=[\d.]))?", RegexOptions.IgnoreCase)]
    private static partial Regex LeadPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpacePattern();

    public ParsedIngredient ParseIngredient(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
            throw new ArgumentException("Input cannot be empty", nameof(input));

        var notes = new List<string>();
        var text = ExtractParentheses(Normalize(input), notes);
        var result = new ParsedIngredient();

        var lead = LeadPattern().Match(text);
        if (lead.Groups["about"].Success)
            notes.Insert(0, "about");
        var position = lead.Length;

        if (TryReadAmount(text, ref position, out var quantity))
        {
            var afterAmount = position;
            result.Unit = ReadUnit(text, ref position, notes);
            if (result.Unit == null && afterAmount < text.Length && char.IsLetter(text[afterAmount]))
            {
                // "7up": digits stuck to a word that is no unit belong to the name.
                position = lead.Length;
            }
            else
            {
                result.Quantity = quantity > 0 ? quantity : null;
            }

            if (result.Unit != null)
                ReadFurtherAmounts(text, ref position, notes);
        }
        else if (BareMeasurePattern().IsMatch(text, position))
        {
            // "Pinch of salt", "teaspoon turmeric".
            result.Unit = ReadUnit(text, ref position, notes)?.ToLowerInvariant();
        }

        result.Name = ReadName(text[position..], notes, afterUnit: result.Unit != null);
        if (result.Name.Length == 0)
        {
            // "4 cloves": the word read as a unit is the ingredient.
            result.Name = result.Unit ?? CollapseSpaces(input);
            result.Unit = null;
        }
        result.Notes = notes.Count > 0 ? string.Join(", ", notes) : null;
        return result;
    }

    private static string CollapseSpaces(string text) => SpacePattern().Replace(text, " ").Trim();

    // Web pages send HTML entities, no-break spaces, typographic dashes and two kinds of fraction.
    private static string Normalize(string input)
    {
        var text = new StringBuilder();
        foreach (var c in WebUtility.HtmlDecode(input))
        {
            if (UnicodeFractions.TryGetValue(c, out var fraction))
            {
                if (text.Length > 0 && char.IsDigit(text[^1]))
                    text.Append(' ');
                text.Append(fraction);
                continue;
            }

            text.Append(c switch
            {
                '\u2010' or '\u2011' or '\u2012' or '\u2013' or '\u2014' or '\u2212' => '-',
                '\u2044' => '/',
                _ => c
            });
        }
        return CollapseSpaces(text.ToString());
    }

    // Takes out each outermost (...) with whatever is nested in it: "((3/4 cup, packed))" is one note. The text after a
    // "(" that never closes stays.
    private static string ExtractParentheses(string text, List<string> notes)
    {
        var closing = ClosingParentheses(text);
        var kept = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            if (!closing.TryGetValue(i, out var end))
            {
                kept.Append(text[i] is '(' or ')' ? ' ' : text[i]);
                continue;
            }

            var content = text[(i + 1)..end].Trim(' ', ',');
            if (content.StartsWith('(') && ClosingParentheses(content).GetValueOrDefault(0) == content.Length - 1)
                content = content[1..^1].Trim(' ', ',');
            if (content.Length > 0)
                notes.Add(content);
            kept.Append(' ');
            i = end;
        }
        // "sugar (packed), sifted" must not become "sugar , sifted".
        return CollapseSpaces(kept.ToString()).Replace(" ,", ",");
    }

    // Where each "(" closes. One pass: looking ahead from every "(" took minutes on a long line of nothing else.
    private static Dictionary<int, int> ClosingParentheses(string text)
    {
        var closing = new Dictionary<int, int>();
        var open = new Stack<int>();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '(') open.Push(i);
            else if (text[i] == ')' && open.TryPop(out var start)) closing[start] = i;
        }
        return closing;
    }

    // One number, or the middle of a range ("1-2", "1 to 2", "1 or 2").
    private static bool TryReadAmount(string text, ref int position, out decimal quantity)
    {
        var start = position;
        if (!TryReadNumber(text, ref position, out quantity))
            return false;

        switch (ReadSizeAfterDash(text, position, quantity))
        {
            case AfterDash.SizeOfEach:
                return true;
            case AfterDash.SizeRange:
                position = start;
                return false;
        }

        var range = RangePattern().Match(text, position);
        var after = position + range.Length;
        if (range.Success && TryReadNumber(text, ref after, out var end) && end > quantity)
        {
            quantity = (quantity + end) / 2m;
            position = after;
        }
        return true;
    }

    private enum AfterDash { Other, SizeOfEach, SizeRange }

    // "1 - 14 oz can" and "2 - 15 oz cans" are a count and a size, not 1 to 14 ounces: a page writes one "can", or more
    // "cans", to match the count. "8 - 10 oz bag" stays a range. "6-8-ounce fillets" gives a size and no count.
    private static AfterDash ReadSizeAfterDash(string text, int position, decimal count)
    {
        var m = SizeAfterDashPattern().Match(text, position);
        if (!m.Success || count != decimal.Truncate(count))
            return AfterDash.Other;
        if (m.Groups["box"].Success)
            return m.Groups["many"].Success == (count > 1) ? AfterDash.SizeOfEach : AfterDash.Other;

        var unit = m.Groups["unit"].Value.ToLowerInvariant();
        var spaced = m.Groups["dash"].Length > 1;
        // "2 - 9 inch pie crusts", "1 - 3 pound chicken" (a range would say "pounds").
        if (spaced && (unit.StartsWith("inch") || (count == 1 && m.Groups["size"].Value != "1" && unit is "pound" or "ounce")))
            return AfterDash.SizeOfEach;
        return !spaced && m.Groups["hyphen"].Success ? AfterDash.SizeRange : AfterDash.Other;
    }

    private static bool TryReadNumber(string text, ref int position, out decimal value)
    {
        value = 0;
        var m = NumberPattern().Match(text, position);
        if (!m.Success)
            return false;

        if (m.Groups["den"].Success)
        {
            if (!TryDecimal(m.Groups["num"].Value, out var num) || !TryDecimal(m.Groups["den"].Value, out var den))
                return false;
            // "80/20 ground beef" is a blend, not an amount.
            if (den == 0 || (num > den && den > 16))
                return false;

            var whole = 0m;
            if (m.Groups["int"].Success && !TryDecimal(m.Groups["int"].Value, out whole))
                return false;
            value = whole + num / den;
        }
        else
        {
            var digits = m.Groups["thousands"].Success
                ? m.Groups["thousands"].Value.Replace(",", "")
                : m.Groups["decimal"].Value.Replace(',', '.');
            if (!TryDecimal(digits, out value))
                return false;
        }

        position += m.Length;
        return true;
    }

    // Below a billion, so that adding two of them cannot overflow.
    private static bool TryDecimal(string digits, out decimal value) =>
        decimal.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) && value < 1_000_000_000;

    private static string? ReadUnit(string text, ref int position, List<string> notes)
    {
        var measure = MeasurePattern().Match(text, position);
        var m = UnitPattern().Match(text, position + measure.Length);
        if (!m.Success)
            return null;

        var word = CollapseSpaces(m.Groups["unit"].Value.Replace(".", ""));
        string? unit;
        if (word == "T") unit = "tbsp"; // in recipes a capital T is a tablespoon and a small t a teaspoon
        else if (word == "t") unit = "tsp";
        else if (Units.TryGetValue(word, out var stored)) unit = stored ?? word;
        else return null;

        if (measure.Success)
            notes.Add(measure.Groups["word"].Value.ToLowerInvariant());
        position = m.Index + m.Length;
        return unit;
    }

    // "1 cup plus 2 tablespoons sugar", "100g/3½oz butter": an amount after the first is a note, not part of the name.
    private static void ReadFurtherAmounts(string text, ref int position, List<string> notes)
    {
        while (FurtherAmountPattern().Match(text, position) is { Success: true } join)
        {
            var end = position + join.Length;
            if (!TryReadAmount(text, ref end, out _) || ReadUnit(text, ref end, notes) == null)
                return;

            notes.Add(text[position..end].Trim(' ', ',', '/', '-'));
            position = end;
        }
    }

    private static string ReadName(string rest, List<string> notes, bool afterUnit)
    {
        rest = rest.Trim(' ', ',', '-');
        if (afterUnit && rest.StartsWith("of ", StringComparison.OrdinalIgnoreCase))
            rest = rest[3..];

        var checkedTo = 0;
        var comma = rest.IndexOf(',');
        while (comma >= 0 && rest[checkedTo..comma].Split(' ').All(w => w.Length == 0 || Descriptors.Contains(w)))
        {
            checkedTo = comma + 1;
            comma = rest.IndexOf(',', checkedTo);
        }
        if (comma < 0)
            return rest;

        var after = rest[(comma + 1)..].Trim(' ', ',');
        if (after.Length > 0)
            notes.Add(after);
        return rest[..comma].Trim();
    }
}
