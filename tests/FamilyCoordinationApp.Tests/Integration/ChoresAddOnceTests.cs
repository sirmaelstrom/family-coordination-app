using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;

namespace FamilyCoordinationApp.Tests.Integration;

/// <summary>
/// A chore create whose answer was lost sends the same request again. With the form's request id the server
/// recognises the retry and saves once; without one (an old open tab) every request still creates a row.
/// </summary>
[Trait("kind", "integration")]
public sealed class ChoresAddOnceTests(PostgresContainerFixture postgres) : IClassFixture<PostgresContainerFixture>, IAsyncLifetime
{
    private readonly ChoresWebAppFactory _factory = new(postgres);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task InitializeAsync() => await _factory.EnsureSeededAsync();
    public async Task DisposeAsync() => await _factory.DisposeAsync();

    private HttpClient Alice => _factory.CreateClientAs(ChoresWebAppFactory.UserAEmail);
    private HttpClient Amy => _factory.CreateClientAs(ChoresWebAppFactory.UserA2Email);
    private HttpClient Bob => _factory.CreateClientAs(ChoresWebAppFactory.UserBEmail);

    private sealed record ChoreDto(int id, string name, string? description, string effortTier, uint version);
    private sealed record BoardDto(List<ChoreDto> chores);

    private static string NewId() => "req-" + Guid.NewGuid().ToString("N");

    private static Task<HttpResponseMessage> PostAsync(
        HttpClient c,
        string name,
        string? requestId,
        string effortTier = "quick",
        string? description = null) =>
        c.PostAsJsonAsync("/api/chores/", requestId is null
            ? new { name, description, recurrenceMode = "oneOff", effortTier }
            : (object)new { name, description, recurrenceMode = "oneOff", effortTier, requestId }, Json);

    private static async Task<List<ChoreDto>> BoardChoresAsync(HttpClient c)
    {
        var r = await c.GetAsync("/api/chores/board");
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await r.Content.ReadFromJsonAsync<BoardDto>(Json))!.chores;
    }

    private static async Task<int> CountAsync(HttpClient c, string name) =>
        (await BoardChoresAsync(c)).Count(ch => ch.name == name);

    private static Task<HttpResponseMessage> DeleteAsync(HttpClient c, int choreId, uint version) =>
        c.SendAsync(new HttpRequestMessage(HttpMethod.Delete, $"/api/chores/{choreId}")
        {
            Content = JsonContent.Create(new { version }, options: Json),
        });

    [Fact]
    public async Task Without_an_id_every_request_creates_a_row()
    {
        var name = "Chore NoId " + Guid.NewGuid().ToString("N")[..8];
        (await PostAsync(Alice, name, null)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await PostAsync(Alice, name, null)).StatusCode.Should().Be(HttpStatusCode.Created);
        (await CountAsync(Alice, name)).Should().Be(2);
    }

    [Fact]
    public async Task Same_id_lost_answer_retry_creates_once_and_answers_with_saved_chore()
    {
        var name = "Chore Retry " + Guid.NewGuid().ToString("N")[..8];
        var id = NewId();
        var first = await PostAsync(Alice, name, id);
        first.StatusCode.Should().Be(HttpStatusCode.Created);
        var saved = (await first.Content.ReadFromJsonAsync<ChoreDto>(Json))!;

        var retry = await PostAsync(Alice, name, id);
        retry.StatusCode.Should().Be(HttpStatusCode.OK);
        (await retry.Content.ReadFromJsonAsync<ChoreDto>(Json))!.id.Should().Be(saved.id);
        (await CountAsync(Alice, name)).Should().Be(1);
    }

    [Fact]
    public async Task Two_deliberate_identical_submissions_with_new_ids_create_two_rows()
    {
        var name = "Chore Deliberate " + Guid.NewGuid().ToString("N")[..8];
        (await PostAsync(Alice, name, NewId())).StatusCode.Should().Be(HttpStatusCode.Created);
        (await PostAsync(Alice, name, NewId())).StatusCode.Should().Be(HttpStatusCode.Created);
        (await CountAsync(Alice, name)).Should().Be(2);
    }

    [Fact]
    public async Task Same_id_with_edited_field_is_refused_and_new_id_saves_as_typed()
    {
        var name = "Chore Edit " + Guid.NewGuid().ToString("N")[..8];
        var id = NewId();
        (await PostAsync(Alice, name, id, effortTier: "quick")).StatusCode.Should().Be(HttpStatusCode.Created);

        var sameIdEdited = await PostAsync(Alice, name, id, effortTier: "bigJob");
        sameIdEdited.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Client gives an edited submission a new requestId: saved as typed.
        var newIdEdited = await PostAsync(Alice, name, NewId(), effortTier: "bigJob");
        newIdEdited.StatusCode.Should().Be(HttpStatusCode.Created);

        var rows = (await BoardChoresAsync(Alice)).Where(c => c.name == name).ToList();
        rows.Should().HaveCount(2);
        rows.Select(c => c.effortTier).Should().BeEquivalentTo(["Quick", "BigJob"]);
    }

    [Fact]
    public async Task Retry_after_delete_does_not_bring_chore_back()
    {
        var name = "Chore Deleted " + Guid.NewGuid().ToString("N")[..8];
        var id = NewId();
        var saved = (await (await PostAsync(Alice, name, id)).Content.ReadFromJsonAsync<ChoreDto>(Json))!;
        (await DeleteAsync(Amy, saved.id, saved.version)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var retry = await PostAsync(Alice, name, id);
        retry.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await retry.Content.ReadAsStringAsync()).Should().Contain("has since been deleted");
        (await CountAsync(Alice, name)).Should().Be(0);
    }

    [Fact]
    public async Task Retry_after_delete_never_answers_with_chore_that_reused_its_id()
    {
        var start = _factory.Clock.GetUtcNow().UtcDateTime;
        _factory.Clock.SetUtcNow(start.AddTicks(7));

        var firstName = "Chore ReuseA " + Guid.NewGuid().ToString("N")[..8];
        var secondName = "Chore ReuseB " + Guid.NewGuid().ToString("N")[..8];
        var id = NewId();

        var first = (await (await PostAsync(Alice, firstName, id)).Content.ReadFromJsonAsync<ChoreDto>(Json))!;
        (await PostAsync(Alice, firstName, id)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await DeleteAsync(Amy, first.id, first.version)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        _factory.Clock.SetUtcNow(start.AddSeconds(1));
        var replacement = (await (await PostAsync(Amy, secondName, NewId())).Content.ReadFromJsonAsync<ChoreDto>(Json))!;
        replacement.id.Should().Be(first.id, "deleting the newest chore hands its max+1 id to the next one");

        var retry = await PostAsync(Alice, firstName, id);
        retry.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await retry.Content.ReadAsStringAsync()).Should().Contain("has since been deleted");
        (await CountAsync(Alice, firstName)).Should().Be(0);
        (await CountAsync(Alice, secondName)).Should().Be(1);
    }

    [Fact]
    public async Task Same_id_across_members_and_households_never_returns_anothers_row()
    {
        var aliceName = "Chore Alice " + Guid.NewGuid().ToString("N")[..8];
        var amyName = "Chore Amy " + Guid.NewGuid().ToString("N")[..8];
        var bobName = "Chore Bob " + Guid.NewGuid().ToString("N")[..8];
        var id = NewId();

        var a = (await (await PostAsync(Alice, aliceName, id)).Content.ReadFromJsonAsync<ChoreDto>(Json))!;
        var a2Resp = await PostAsync(Amy, amyName, id);
        a2Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var a2 = (await a2Resp.Content.ReadFromJsonAsync<ChoreDto>(Json))!;
        a2.id.Should().NotBe(a.id);
        a2.name.Should().Be(amyName);

        var bResp = await PostAsync(Bob, bobName, id);
        bResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var b = (await bResp.Content.ReadFromJsonAsync<ChoreDto>(Json))!;
        b.name.Should().Be(bobName);
        (await BoardChoresAsync(Bob)).Should().NotContain(c => c.name == aliceName);
    }

    [Fact]
    public async Task Concurrent_retries_while_first_is_running_create_one_row_and_answer_both()
    {
        var name = "Chore Concurrent " + Guid.NewGuid().ToString("N")[..8];
        var id = NewId();
        var answers = await Task.WhenAll(PostAsync(Alice, name, id), PostAsync(Alice, name, id));
        answers.Should().OnlyContain(r => r.IsSuccessStatusCode);
        var ids = await Task.WhenAll(answers.Select(async r => (await r.Content.ReadFromJsonAsync<ChoreDto>(Json))!.id));
        ids.Distinct().Should().ContainSingle();
        (await CountAsync(Alice, name)).Should().Be(1);
    }

    [Fact]
    public async Task Malformed_id_is_refused_and_creates_nothing()
    {
        var name = "Chore BadId " + Guid.NewGuid().ToString("N")[..8];
        var r = await PostAsync(Alice, name, "x");
        r.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await CountAsync(Alice, name)).Should().Be(0);
    }
}
