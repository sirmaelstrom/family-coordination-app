using System.Globalization;
using FamilyCoordinationApp.Services;
using FamilyCoordinationApp.Services.Interfaces;

namespace FamilyCoordinationApp.Tests.Services;

public class IngredientParserTests
{
    private readonly IIngredientParser _parser;

    public IngredientParserTests()
    {
        _parser = new IngredientParser();
    }

    [Fact]
    public void ParseIngredient_SimpleQuantityAndUnit_ParsesCorrectly()
    {
        var result = _parser.ParseIngredient("2 cups flour");

        Assert.Equal(2m, result.Quantity);
        Assert.Equal("cups", result.Unit);
        Assert.Equal("flour", result.Name);
        Assert.Null(result.Notes);
    }

    [Fact]
    public void ParseIngredient_SimpleFraction_ParsesCorrectly()
    {
        var result = _parser.ParseIngredient("1/2 cup milk");

        Assert.Equal(0.5m, result.Quantity);
        Assert.Equal("cup", result.Unit);
        Assert.Equal("milk", result.Name);
        Assert.Null(result.Notes);
    }

    [Fact]
    public void ParseIngredient_MixedFraction_ParsesCorrectly()
    {
        var result = _parser.ParseIngredient("1 1/2 cups flour");

        Assert.Equal(1.5m, result.Quantity);
        Assert.Equal("cups", result.Unit);
        Assert.Equal("flour", result.Name);
        Assert.Null(result.Notes);
    }

    [Fact]
    public void ParseIngredient_UnitlessQuantity_ParsesCorrectly()
    {
        var result = _parser.ParseIngredient("3 eggs");

        Assert.Equal(3m, result.Quantity);
        Assert.Null(result.Unit);
        Assert.Equal("eggs", result.Name);
        Assert.Null(result.Notes);
    }

    [Fact]
    public void ParseIngredient_NoQuantity_ParsesCorrectly()
    {
        var result = _parser.ParseIngredient("salt to taste");

        Assert.Null(result.Quantity);
        Assert.Null(result.Unit);
        Assert.Equal("salt to taste", result.Name);
        Assert.Null(result.Notes);
    }

    [Fact]
    public void ParseIngredient_WithCommaNote_ParsesCorrectly()
    {
        var result = _parser.ParseIngredient("2 lbs chicken breast, boneless");

        Assert.Equal(2m, result.Quantity);
        Assert.Equal("lbs", result.Unit);
        Assert.Equal("chicken breast", result.Name);
        Assert.Equal("boneless", result.Notes);
    }

    [Fact]
    public void ParseIngredient_WithParenthesesNote_ParsesCorrectly()
    {
        var result = _parser.ParseIngredient("1 (14 oz) can diced tomatoes");

        Assert.Equal(1m, result.Quantity);
        Assert.Equal("can", result.Unit);
        Assert.Equal("diced tomatoes", result.Name);
        Assert.Equal("14 oz", result.Notes);
    }

    [Fact]
    public void ParseIngredient_RangeQuantity_UsesAverageMidpoint()
    {
        var result = _parser.ParseIngredient("2-3 cloves garlic, minced");

        Assert.Equal(2.5m, result.Quantity);
        Assert.Equal("cloves", result.Unit);
        Assert.Equal("garlic", result.Name);
        Assert.Equal("minced", result.Notes);
    }

    [Fact]
    public void ParseIngredient_UnicodeFraction_ParsesCorrectly()
    {
        var result = _parser.ParseIngredient("½ cup sugar");

        Assert.Equal(0.5m, result.Quantity);
        Assert.Equal("cup", result.Unit);
        Assert.Equal("sugar", result.Name);
        Assert.Null(result.Notes);
    }

    [Fact]
    public void ParseIngredient_UnicodeMixedFraction_ParsesCorrectly()
    {
        var result = _parser.ParseIngredient("1½ cups flour");

        Assert.Equal(1.5m, result.Quantity);
        Assert.Equal("cups", result.Unit);
        Assert.Equal("flour", result.Name);
        Assert.Null(result.Notes);
    }

    [Fact]
    public void ParseIngredient_TablespoonAbbreviation_ParsesCorrectly()
    {
        var result = _parser.ParseIngredient("2 tbsp butter");

        Assert.Equal(2m, result.Quantity);
        Assert.Equal("tbsp", result.Unit);
        Assert.Equal("butter", result.Name);
        Assert.Null(result.Notes);
    }

    [Fact]
    public void ParseIngredient_TeaspoonFull_ParsesCorrectly()
    {
        var result = _parser.ParseIngredient("1 teaspoon vanilla extract");

        Assert.Equal(1m, result.Quantity);
        Assert.Equal("teaspoon", result.Unit);
        Assert.Equal("vanilla extract", result.Name);
        Assert.Null(result.Notes);
    }

    [Fact]
    public void ParseIngredient_MetricWeight_ParsesCorrectly()
    {
        var result = _parser.ParseIngredient("500 g ground beef");

        Assert.Equal(500m, result.Quantity);
        Assert.Equal("g", result.Unit);
        Assert.Equal("ground beef", result.Name);
        Assert.Null(result.Notes);
    }

    [Fact]
    public void ParseIngredient_MetricVolume_ParsesCorrectly()
    {
        var result = _parser.ParseIngredient("250 ml milk");

        Assert.Equal(250m, result.Quantity);
        Assert.Equal("ml", result.Unit);
        Assert.Equal("milk", result.Name);
        Assert.Null(result.Notes);
    }

    [Fact]
    public void ParseIngredient_FluidOunces_ParsesCorrectly()
    {
        var result = _parser.ParseIngredient("8 fl oz water");

        Assert.Equal(8m, result.Quantity);
        Assert.Equal("fl oz", result.Unit);
        Assert.Equal("water", result.Name);
        Assert.Null(result.Notes);
    }

    [Fact]
    public void ParseIngredient_MultipleParenthesesNotes_ParsesCorrectly()
    {
        var result = _parser.ParseIngredient("2 (15 oz) cans black beans, drained and rinsed");

        Assert.Equal(2m, result.Quantity);
        Assert.Equal("cans", result.Unit);
        Assert.Equal("black beans", result.Name);
        Assert.Equal("15 oz, drained and rinsed", result.Notes);
    }

    [Fact]
    public void ParseIngredient_DecimalQuantity_ParsesCorrectly()
    {
        var result = _parser.ParseIngredient("0.5 cup olive oil");

        Assert.Equal(0.5m, result.Quantity);
        Assert.Equal("cup", result.Unit);
        Assert.Equal("olive oil", result.Name);
        Assert.Null(result.Notes);
    }

    [Fact]
    public void ParseIngredient_PluralUnit_ParsesAsIs()
    {
        var result = _parser.ParseIngredient("3 tablespoons honey");

        Assert.Equal(3m, result.Quantity);
        Assert.Equal("tablespoons", result.Unit);
        Assert.Equal("honey", result.Name);
        Assert.Null(result.Notes);
    }

    // Lines as real recipe pages write them. Quantity is a string because an attribute cannot hold a decimal.
    [Theory]
    // Ranges are stored as their middle, however the page joins the two ends.
    [InlineData("1 to 2 cups flour", "1.5", "cups", "flour", null)]
    [InlineData("1 - 2 cups flour", "1.5", "cups", "flour", null)]
    [InlineData("1–2 cups flour", "1.5", "cups", "flour", null)]
    [InlineData("2- 3 cups rice", "2.5", "cups", "rice", null)]
    [InlineData("1½-2 cups flour", "1.75", "cups", "flour", null)]
    [InlineData("1 or 2 jalapenos, minced", "1.5", null, "jalapenos", "minced")]
    [InlineData("6&#8211;8 chicken wings", "7", null, "chicken wings", null)]
    // Mixed numbers, thousands, decimal commas, the fraction slash.
    [InlineData("2-1/2 cups flour", "2.5", "cups", "flour", null)]
    [InlineData("1 and 1/2 cups buttermilk", "1.5", "cups", "buttermilk", null)]
    [InlineData("1,000 g beef", "1000", "g", "beef", null)]
    [InlineData("1,5 dl cream", "1.5", "dl", "cream", null)]
    [InlineData("1\u20442 cup sugar", "0.5", "cup", "sugar", null)]
    [InlineData("1&frac12; sticks unsalted butter", "1.5", "sticks", "unsalted butter", null)]
    // Units stuck to the number, abbreviated, or preceded by a no-break space.
    [InlineData("500g flour", "500", "g", "flour", null)]
    [InlineData("2 tbsp. butter", "2", "tbsp", "butter", null)]
    [InlineData("1 T honey", "1", "tbsp", "honey", null)]
    [InlineData("1 t salt", "1", "tsp", "salt", null)]
    [InlineData("8 fluid ounces water", "8", "fl oz", "water", null)]
    [InlineData("1\u00A0cup\u00A0sugar", "1", "cup", "sugar", null)]
    [InlineData("1 cup of milk", "1", "cup", "milk", null)]
    [InlineData("1 heaping tablespoon cocoa", "1", "tablespoon", "cocoa", "heaping")]
    // A measure with no number in front.
    [InlineData("Pinch of salt", null, "pinch", "salt", null)]
    [InlineData("teaspoon turmeric", null, "teaspoon", "turmeric", null)]
    [InlineData("Dashi stock", null, null, "Dashi stock", null)]
    // A second amount is a note.
    [InlineData("1 cup plus 2 tablespoons sugar", "1", "cup", "sugar", "plus 2 tablespoons")]
    [InlineData("100g/3½oz butter, softened", "100", "g", "butter", "3 1/2oz, softened")]
    // The comma that ends the name is not one between two descriptions of it.
    [InlineData("1 lb boneless, skinless chicken thighs, trimmed", "1", "lb", "boneless, skinless chicken thighs", "trimmed")]
    [InlineData("1, 14 oz can condensed milk", "1", null, "14 oz can condensed milk", null)]
    // Doubled and nested brackets.
    [InlineData("150 g brown sugar ((3/4 cup, packed))", "150", "g", "brown sugar", "3/4 cup, packed")]
    [InlineData("1 cup edamame (thawed (optional))", "1", "cup", "edamame", "thawed (optional)")]
    // The size of a package, a cut or a blend is not the amount, and no amount is below zero.
    [InlineData("1 14- ounce can coconut milk", "1", null, "14- ounce can coconut milk", null)]
    [InlineData("2 8- to 12-ounce rib-eye steaks", "2", null, "8- to 12-ounce rib-eye steaks", null)]
    [InlineData("7- to 8-pound pork butt", null, null, "7- to 8-pound pork butt", null)]
    [InlineData("4 1/4-inch slices ham", "4", null, "1/4-inch slices ham", null)]
    [InlineData("2\" piece ginger", null, null, "2\" piece ginger", null)]
    [InlineData("80/20 ground beef", null, null, "80/20 ground beef", null)]
    [InlineData("2% milk", null, null, "2% milk", null)]
    [InlineData("7up", null, null, "7up", null)]
    [InlineData("0 As required salt", null, null, "As required salt", null)]
    // A decimal as long as the page's own arithmetic left it.
    [InlineData("0.33333334326744 cup sugar", "0.33333334326744", "cup", "sugar", null)]
    [InlineData("0.6667 cup milk", "0.6667", "cup", "milk", null)]
    // A dash between a count and the size of each is not a range; one between two sizes of the same package is.
    [InlineData("1 - 14 ounce can diced tomatoes", "1", null, "14 ounce can diced tomatoes", null)]
    [InlineData("2 - 15 oz cans pumpkin puree", "2", null, "15 oz cans pumpkin puree", null)]
    [InlineData("1\u201316-ounce package extra-firm tofu, drained", "1", null, "16-ounce package extra-firm tofu", "drained")]
    [InlineData("1 - 3 pound whole roaster chicken", "1", null, "3 pound whole roaster chicken", null)]
    [InlineData("2 - 9 inch pie crusts", "2", null, "9 inch pie crusts", null)]
    [InlineData("8 - 10 oz bag spinach", "9", "oz", "bag spinach", null)]
    [InlineData("1 - 2 pounds chicken", "1.5", "pounds", "chicken", null)]
    [InlineData("6-8-ounce salmon fillets", null, null, "6-8-ounce salmon fillets", null)]
    // Too large to be an amount, or to add up.
    [InlineData("60000000000000000000000000000 - 70000000000000000000000000000 cups x", null, null,
        "60000000000000000000000000000 - 70000000000000000000000000000 cups x", null)]
    // Never an empty name.
    [InlineData("4 cloves", "4", null, "cloves", null)]
    [InlineData("(optional)", null, null, "(optional)", "optional")]
    public void ParseIngredient_LineFromARecipePage_ReadsAmountUnitNameAndNotes(
        string line, string? quantity, string? unit, string name, string? notes)
    {
        var result = _parser.ParseIngredient(line);

        Assert.Equal(quantity == null ? null : decimal.Parse(quantity, CultureInfo.InvariantCulture), result.Quantity);
        Assert.Equal(unit, result.Unit);
        Assert.Equal(name, result.Name);
        Assert.Equal(notes, result.Notes);
    }

    [Theory(Timeout = 20_000)]
    [InlineData("(")]
    [InlineData("()")]
    [InlineData("fresh,")]
    public async Task ParseIngredient_HostileLine_DoesNotHang(string repeated)
    {
        var line = string.Concat(Enumerable.Repeat(repeated, 1_000_000 / repeated.Length));

        await Task.Run(() => _parser.ParseIngredient(line));
    }
}
