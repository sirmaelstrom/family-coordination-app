using System.Text.Json.Serialization;
using FamilyCoordinationApp.Services;

namespace FamilyCoordinationApp.Models.SchemaOrg;

/// <summary>
/// POCO for schema.org Recipe type (https://schema.org/Recipe).
/// Used to deserialize JSON-LD from recipe websites.
/// </summary>
[JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
public class RecipeSchema
{
    [JsonPropertyName("@context")]
    public string? Context { get; set; }

    [JsonPropertyName("@type")]
    public object? Type { get; set; } // Can be string "Recipe" or array ["Recipe", "NewsArticle"]

    [JsonPropertyName("name")]
    [JsonConverter(typeof(LenientTextConverter))]
    public string? Name { get; set; }

    [JsonPropertyName("image")]
    public object? Image { get; set; } // Can be string URL or ImageObject

    [JsonPropertyName("description")]
    [JsonConverter(typeof(LenientTextConverter))]
    public string? Description { get; set; }

    [JsonPropertyName("recipeIngredient")]
    [JsonConverter(typeof(LenientTextListConverter))]
    public string[]? RecipeIngredient { get; set; }

    /// <summary>schema.org's older name for <see cref="RecipeIngredient"/>, which some sites still publish.</summary>
    [JsonPropertyName("ingredients")]
    [JsonConverter(typeof(LenientTextListConverter))]
    public string[]? Ingredients { get; set; }

    [JsonPropertyName("recipeInstructions")]
    public object? RecipeInstructions { get; set; } // A text, or steps and sections of steps

    [JsonPropertyName("prepTime")]
    [JsonConverter(typeof(LenientTextConverter))]
    public string? PrepTime { get; set; } // ISO 8601 duration: "PT15M"

    [JsonPropertyName("cookTime")]
    [JsonConverter(typeof(LenientTextConverter))]
    public string? CookTime { get; set; } // ISO 8601 duration: "PT30M"

    [JsonPropertyName("recipeYield")]
    public object? RecipeYield { get; set; } // Can be string "4 servings" or number

    [JsonPropertyName("recipeCategory")]
    public object? RecipeCategory { get; set; } // Can be string or array

    [JsonPropertyName("recipeCuisine")]
    public object? RecipeCuisine { get; set; } // Can be string or array

    [JsonPropertyName("author")]
    public object? Author { get; set; } // Can be string or Person object
}
