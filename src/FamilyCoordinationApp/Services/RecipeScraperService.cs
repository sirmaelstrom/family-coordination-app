using System.Text.Json;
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

        RecipeSchema? incomplete = null;
        foreach (var script in jsonLdScripts)
        {
            var jsonContent = script.TextContent;
            if (string.IsNullOrWhiteSpace(jsonContent))
                continue;

            try
            {
                foreach (var recipe in RecipeJsonLd.Read(jsonContent))
                {
                    // A page can describe its recipe twice, once without ingredients. The full one wins.
                    if (recipe.RecipeIngredient is { Length: > 0 })
                    {
                        logger.LogInformation("Extracted recipe '{Name}' from JSON-LD", recipe.Name);
                        return recipe;
                    }
                    incomplete ??= recipe;
                }
            }
            catch (JsonException ex)
            {
                logger.LogDebug(ex, "Failed to parse JSON-LD script: {Content}", jsonContent[..Math.Min(100, jsonContent.Length)]);
                // Try next script tag
            }
        }

        if (incomplete == null)
            logger.LogWarning("No Recipe JSON-LD found in HTML");
        return incomplete;
    }

    public async Task<ScrapedRecipe> ScrapeRecipeAsync(string url, CancellationToken cancellationToken = default)
    {
        var (html, pageUrl) = await FetchPageAsync(url, cancellationToken);
        return new ScrapedRecipe(await ExtractJsonLdAsync(html, cancellationToken), pageUrl);
    }
}
