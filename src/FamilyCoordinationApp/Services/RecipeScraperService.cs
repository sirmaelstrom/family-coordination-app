using System.Text.Json;
using System.Text.Json.Serialization;
using AngleSharp.Html.Parser;
using FamilyCoordinationApp.Models.SchemaOrg;
using FamilyCoordinationApp.Services.AgentAccess;

namespace FamilyCoordinationApp.Services;

public interface IRecipeScraperService
{
    /// <summary>
    /// Fetches HTML content from URL through the SSRF-hardened <see cref="SafeRecipeFetcher"/>.
    /// </summary>
    Task<string> FetchHtmlAsync(string url, CancellationToken cancellationToken = default);

    /// <summary>
    /// Extracts RecipeSchema from JSON-LD script tags in HTML.
    /// Returns null if no Recipe JSON-LD found.
    /// </summary>
    Task<RecipeSchema?> ExtractJsonLdAsync(string html, CancellationToken cancellationToken = default);

    /// <summary>
    /// Fetches URL and extracts Recipe JSON-LD in one operation, with the address the page was finally served from.
    /// </summary>
    Task<ScrapedRecipe> ScrapeRecipeAsync(string url, CancellationToken cancellationToken = default);
}

/// <summary>
/// A page's Recipe JSON-LD (null when it has none) and the address the page was finally served from, after any
/// redirects: the base its relative links (a schema.org <c>image</c> such as <c>/images/pie.jpg</c>) resolve against.
/// </summary>
public sealed record ScrapedRecipe(RecipeSchema? Schema, Uri PageUrl);

public class RecipeScraperService(
    SafeRecipeFetcher safeRecipeFetcher,
    ILogger<RecipeScraperService> logger) : IRecipeScraperService
{
    private readonly HtmlParser _htmlParser = new();

    // Use lenient JSON options to handle edge cases from various recipe sites
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals,
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Skip
    };

    public async Task<string> FetchHtmlAsync(string url, CancellationToken cancellationToken = default) =>
        (await FetchPageAsync(url, cancellationToken)).Html;

    /// <summary>The page's HTML and the address it was finally served from, fetched through <see cref="SafeRecipeFetcher"/>.</summary>
    private async Task<(string Html, Uri PageUrl)> FetchPageAsync(string url, CancellationToken cancellationToken)
    {
        logger.LogInformation("Fetching recipe from {Url}", url);

        var page = await safeRecipeFetcher.FetchPageAsync(url, cancellationToken);
        return (page.Html, page.FinalUrl);
    }

    public async Task<RecipeSchema?> ExtractJsonLdAsync(string html, CancellationToken cancellationToken = default)
    {
        var document = await _htmlParser.ParseDocumentAsync(html, cancellationToken);

        // Query for JSON-LD script tags
        var jsonLdScripts = document.QuerySelectorAll("script[type='application/ld+json']");

        foreach (var script in jsonLdScripts)
        {
            var jsonContent = script.TextContent;
            if (string.IsNullOrWhiteSpace(jsonContent))
                continue;

            try
            {
                var recipe = TryParseRecipeFromJson(jsonContent);
                if (recipe != null)
                {
                    logger.LogInformation("Extracted recipe '{Name}' from JSON-LD", recipe.Name);
                    return recipe;
                }
            }
            catch (JsonException ex)
            {
                logger.LogDebug(ex, "Failed to parse JSON-LD script: {Content}", jsonContent[..Math.Min(100, jsonContent.Length)]);
                // Try next script tag
            }
        }

        logger.LogWarning("No Recipe JSON-LD found in HTML");
        return null;
    }

    public async Task<ScrapedRecipe> ScrapeRecipeAsync(string url, CancellationToken cancellationToken = default)
    {
        var (html, pageUrl) = await FetchPageAsync(url, cancellationToken);
        return new ScrapedRecipe(await ExtractJsonLdAsync(html, cancellationToken), pageUrl);
    }

    private static RecipeSchema? TryParseRecipeFromJson(string jsonContent)
    {
        var trimmed = jsonContent.Trim();

        // Handle array format: [{...}, {...}]
        if (trimmed.StartsWith('['))
        {
            var items = JsonSerializer.Deserialize<JsonElement[]>(trimmed);
            if (items != null)
            {
                foreach (var item in items)
                {
                    var recipe = TryParseRecipeElement(item);
                    if (recipe != null)
                        return recipe;
                }
            }
            return null;
        }

        // Handle single object format: {...}
        var element = JsonSerializer.Deserialize<JsonElement>(trimmed);
        return TryParseRecipeElement(element);
    }

    private static RecipeSchema? TryParseRecipeElement(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return null;

        // Check @type property
        if (element.TryGetProperty("@type", out var typeProperty))
        {
            // Handle @type as string or array (e.g., ["Recipe", "NewsArticle"])
            var isRecipe = false;
            if (typeProperty.ValueKind == JsonValueKind.String)
            {
                isRecipe = typeProperty.GetString() == "Recipe";
            }
            else if (typeProperty.ValueKind == JsonValueKind.Array)
            {
                foreach (var typeItem in typeProperty.EnumerateArray())
                {
                    if (typeItem.ValueKind == JsonValueKind.String && typeItem.GetString() == "Recipe")
                    {
                        isRecipe = true;
                        break;
                    }
                }
            }

            if (isRecipe)
            {
                return JsonSerializer.Deserialize<RecipeSchema>(element.GetRawText(), JsonOptions);
            }

            // Handle @graph structure: { "@graph": [{...Recipe...}] }
            if (element.TryGetProperty("@graph", out var graphProperty) && graphProperty.ValueKind == JsonValueKind.Array)
            {
                foreach (var graphItem in graphProperty.EnumerateArray())
                {
                    var recipe = TryParseRecipeElement(graphItem);
                    if (recipe != null)
                        return recipe;
                }
            }
        }

        // Check if @graph exists without @type at root
        if (element.TryGetProperty("@graph", out var graph) && graph.ValueKind == JsonValueKind.Array)
        {
            foreach (var graphItem in graph.EnumerateArray())
            {
                var recipe = TryParseRecipeElement(graphItem);
                if (recipe != null)
                    return recipe;
            }
        }

        return null;
    }
}
