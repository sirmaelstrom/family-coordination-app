using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace FamilyCoordinationApp.Tests.Integration;

/// <summary>
/// A phone whose add was saved but whose answer was lost sends the same add again. With the dialog's request id the
/// server recognises it; without one (an old open tab) every request still adds a row.
/// </summary>
[Trait("kind", "integration")]
public sealed class ShoppingListAddOnceTests(PostgresContainerFixture postgres) : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    private readonly ChoresWebAppFactory _factory = new(postgres);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task InitializeAsync() => await _factory.EnsureSeededAsync();
    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private HttpClient Alice => _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);
    private HttpClient Amy => _factory.CreateClientAs(ChoresWebAppFactory.UserA2Email);
    private HttpClient Bob => _factory.CreateClientAs(ChoresWebAppFactory.UserBEmail);

    private sealed record Summary(int id, string name);
    private sealed record Item(int id, string name, decimal? quantity, string? unit, string category, bool isChecked, uint version);
    private sealed record ListDto(int id, List<Item> items);

    private static async Task<int> NewListAsync(HttpClient c)
    {
        var r = await c.PostAsJsonAsync("/api/shopping-lists/", new { name = "AddOnce " + Guid.NewGuid().ToString("N")[..8] }, Json);
        r.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await r.Content.ReadFromJsonAsync<Summary>(Json))!.id;
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient c, int listId, string name, decimal qty, string? requestId) =>
        c.PostAsJsonAsync($"/api/shopping-lists/{listId}/items",
            requestId is null ? new { name, quantity = qty, category = "Dairy" } : (object)new { name, quantity = qty, category = "Dairy", requestId }, Json);

    private static async Task<List<Item>> ItemsAsync(HttpClient c, int listId)
    {
        var r = await c.GetAsync($"/api/shopping-lists/{listId}");
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await r.Content.ReadFromJsonAsync<ListDto>(Json))!.items;
    }

    private static async Task<int> RowsAsync(HttpClient c, int listId, string name) =>
        (await ItemsAsync(c, listId)).Count(i => i.name == name);

    private static string NewId() => "req-" + Guid.NewGuid().ToString("N");

    [Fact]
    public async Task Without_an_id_every_request_adds_a_row()
    {
        var list = await NewListAsync(Alice);
        (await PostAsync(Alice, list, "Milk", 1, null)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await PostAsync(Alice, list, "Milk", 1, null)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await RowsAsync(Alice, list, "Milk")).Should().Be(2);
    }

    [Fact]
    public async Task Same_id_lost_answer_retry_adds_once_and_answers_with_the_saved_item()
    {
        var list = await NewListAsync(Alice);
        var id = NewId();
        var first = await PostAsync(Alice, list, "Milk", 1, id); // the answer the phone never got
        first.StatusCode.Should().Be(HttpStatusCode.Created);
        var saved = (await first.Content.ReadFromJsonAsync<Item>(Json))!;
        var retry = await PostAsync(Alice, list, "Milk", 1, id);
        var rows = await RowsAsync(Alice, list, "Milk");
        retry.IsSuccessStatusCode.Should().BeTrue();
        (await retry.Content.ReadFromJsonAsync<Item>(Json))!.id.Should().Be(saved.id);
        rows.Should().Be(1);
    }

    [Fact]
    public async Task Two_shoppers_each_adding_milk_get_two_rows_even_with_the_same_id_string()
    {
        var list = await NewListAsync(Alice);
        var id = NewId();
        (await PostAsync(Alice, list, "Milk", 1, id)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await PostAsync(Amy, list, "Milk", 1, id)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await RowsAsync(Alice, list, "Milk")).Should().Be(2);
    }

    [Fact]
    public async Task Same_shopper_two_separate_dialogs_gets_two_rows()
    {
        var list = await NewListAsync(Alice);
        (await PostAsync(Alice, list, "Milk", 1, NewId())).StatusCode.Should().Be(HttpStatusCode.Created);
        (await PostAsync(Alice, list, "Milk", 1, NewId())).StatusCode.Should().Be(HttpStatusCode.Created);
        (await RowsAsync(Alice, list, "Milk")).Should().Be(2);
    }

    [Fact]
    public async Task Same_id_with_an_edited_amount_is_refused_and_never_overwrites()
    {
        var list = await NewListAsync(Alice);
        var id = NewId();
        (await PostAsync(Alice, list, "Milk", 1, id)).StatusCode.Should().Be(HttpStatusCode.Created);
        var edited = await PostAsync(Alice, list, "Milk", 2, id);
        var items = (await ItemsAsync(Alice, list)).Where(i => i.name == "Milk").ToList();
        edited.StatusCode.Should().Be(HttpStatusCode.Conflict);
        items.Should().ContainSingle().Which.quantity.Should().Be(1);
    }

    [Fact]
    public async Task Two_copies_of_one_request_at_the_same_moment_add_once_and_both_are_answered()
    {
        var list = await NewListAsync(Alice);
        var id = NewId();
        var answers = await Task.WhenAll(PostAsync(Alice, list, "Milk", 1, id), PostAsync(Alice, list, "Milk", 1, id));
        var rows = await RowsAsync(Alice, list, "Milk");
        answers.Should().OnlyContain(a => a.IsSuccessStatusCode);
        var ids = await Task.WhenAll(answers.Select(async a => (await a.Content.ReadFromJsonAsync<Item>(Json))!.id));
        ids.Distinct().Should().ContainSingle();
        rows.Should().Be(1);
    }

    [Fact]
    public async Task Repeat_after_someone_else_deleted_it_does_not_bring_it_back()
    {
        var list = await NewListAsync(Alice);
        var id = NewId();
        var saved = (await (await PostAsync(Alice, list, "Milk", 1, id)).Content.ReadFromJsonAsync<Item>(Json))!;
        (await Amy.DeleteAsync($"/api/shopping-lists/{list}/items/{saved.id}?version={saved.version}")).IsSuccessStatusCode.Should().BeTrue();
        var retry = await PostAsync(Alice, list, "Milk", 1, id);
        var rows = await RowsAsync(Alice, list, "Milk");
        retry.StatusCode.Should().Be(HttpStatusCode.Conflict);
        rows.Should().Be(0);
    }

    [Fact]
    public async Task Repeat_after_a_delete_never_answers_with_the_item_that_took_over_its_id()
    {
        // Finer than the database keeps, so this also proves the saved time still matches after a round trip.
        var start = _factory.Clock.GetUtcNow().UtcDateTime;
        _factory.Clock.SetUtcNow(start.AddTicks(7));
        var list = await NewListAsync(Alice);
        var id = NewId();
        var milk = (await (await PostAsync(Alice, list, "Milk", 1, id)).Content.ReadFromJsonAsync<Item>(Json))!;
        (await PostAsync(Alice, list, "Milk", 1, id)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await Amy.DeleteAsync($"/api/shopping-lists/{list}/items/{milk.id}?version={milk.version}")).IsSuccessStatusCode.Should().BeTrue();
        _factory.Clock.SetUtcNow(start.AddSeconds(1));
        var eggs = (await (await PostAsync(Amy, list, "Eggs", 6, NewId())).Content.ReadFromJsonAsync<Item>(Json))!;
        eggs.id.Should().Be(milk.id, "the deleted item's id is handed out again");

        var retry = await PostAsync(Alice, list, "Milk", 1, id);
        retry.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await retry.Content.ReadAsStringAsync()).Should().Contain("has since been removed");
        (await ItemsAsync(Alice, list)).Select(i => i.name).Should().Equal("Eggs");
    }

    [Fact]
    public async Task Repeat_after_someone_else_checked_or_renamed_it_answers_with_their_version()
    {
        var list = await NewListAsync(Alice);
        var id = NewId();
        var saved = (await (await PostAsync(Alice, list, "Milk", 1, id)).Content.ReadFromJsonAsync<Item>(Json))!;
        (await Amy.PatchAsJsonAsync($"/api/shopping-lists/{list}/items/{saved.id}",
            new { isChecked = true, name = "Oat milk", version = saved.version }, Json)).IsSuccessStatusCode.Should().BeTrue();
        var retry = await PostAsync(Alice, list, "Milk", 1, id);
        var all = await ItemsAsync(Alice, list);
        var n = all.Count(i => i.name is "Milk" or "Oat milk");
        retry.IsSuccessStatusCode.Should().BeTrue();
        var answered = (await retry.Content.ReadFromJsonAsync<Item>(Json))!;
        answered.name.Should().Be("Oat milk");
        answered.isChecked.Should().BeTrue();
        n.Should().Be(1);
        all.Single(i => i.id == saved.id).name.Should().Be("Oat milk");
    }

    [Fact]
    public async Task Another_household_reusing_the_id_sees_nothing_of_the_first()
    {
        var aliceList = await NewListAsync(Alice);
        var bobList = await NewListAsync(Bob);
        var id = NewId();
        (await PostAsync(Alice, aliceList, "Milk", 1, id)).StatusCode.Should().Be(HttpStatusCode.Created);
        var bobAnswer = await PostAsync(Bob, bobList, "Eggs", 6, id);
        bobAnswer.StatusCode.Should().Be(HttpStatusCode.Created);
        (await bobAnswer.Content.ReadFromJsonAsync<Item>(Json))!.name.Should().Be("Eggs");
        // List ids are numbered per household, so Bob cannot even address Alice's list; his id only ever finds his own record.
        (await ItemsAsync(Bob, bobList)).Should().NotContain(i => i.name == "Milk");
        (await RowsAsync(Alice, aliceList, "Milk")).Should().Be(1);
        (await RowsAsync(Bob, bobList, "Eggs")).Should().Be(1);
    }

    [Fact]
    public async Task A_malformed_id_is_refused_and_adds_nothing()
    {
        var list = await NewListAsync(Alice);
        var r = await PostAsync(Alice, list, "Milk", 1, "x");
        var rows = await RowsAsync(Alice, list, "Milk");
        r.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        rows.Should().Be(0);
    }
    [Fact]
    public async Task A_request_older_than_a_week_is_refused_in_plain_words_and_adds_nothing()
    {
        var list = await NewListAsync(Alice);
        var id = NewId();
        (await PostAsync(Alice, list, "Milk", 1, id)).StatusCode.Should().Be(HttpStatusCode.Created);

        _factory.Clock.SetUtcNow(_factory.Clock.GetUtcNow().UtcDateTime.AddDays(8));
        var retry = await PostAsync(Alice, list, "Milk", 1, id);
        var said = await retry.Content.ReadAsStringAsync();
        retry.StatusCode.Should().Be(HttpStatusCode.Conflict);
        said.Should().NotContainEquivalentOf("requestId").And.NotContain("ui:");
        (await RowsAsync(Alice, list, "Milk")).Should().Be(1);
    }

    [Fact]
    public async Task The_same_id_with_another_item_is_refused_in_plain_words()
    {
        var list = await NewListAsync(Alice);
        var id = NewId();
        (await PostAsync(Alice, list, "Milk", 1, id)).StatusCode.Should().Be(HttpStatusCode.Created);

        var other = await PostAsync(Alice, list, "Milk", 2, id);
        var said = await other.Content.ReadAsStringAsync();
        other.StatusCode.Should().Be(HttpStatusCode.Conflict);
        said.Should().NotContainEquivalentOf("requestId").And.NotContain("ui:");
    }
}
