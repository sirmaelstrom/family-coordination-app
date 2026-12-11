using System.Net;
using System.Net.Sockets;
using System.Text;
using FamilyCoordinationApp.Services;
using FamilyCoordinationApp.Services.AgentAccess;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace FamilyCoordinationApp.Tests.Services;

/// <summary>
/// The browser import's scrape routes through <see cref="SafeRecipeFetcher"/>: it reports the address the page was
/// finally served from after safe public redirects (quest c001677c) and refuses redirects to internal/CGNAT/ULA hosts.
/// </summary>
public class RecipeScraperServiceTests
{
    private const string Page = """
        <html><head><script type="application/ld+json">
        {"@context":"https://schema.org","@type":"Recipe","name":"Apple pie","image":"apple.png",
         "recipeIngredient":["6 apples"],"recipeInstructions":"Bake it."}
        </script></head><body></body></html>
        """;

    private static string Ok(string body) =>
        $"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}";

    [Fact]
    public async Task ScrapeRecipeAsync_reports_the_address_the_page_was_served_from_after_a_redirect()
    {
        await using var server = new CannedServer(n => n == 0
            ? "HTTP/1.1 302 Found\r\nLocation: http://www.example.com/desserts/fall/apple-pie\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
            : Ok(Page));
        using var fetcher = new SafeRecipeFetcher(server.Connect);
        var scraper = new RecipeScraperService(fetcher, NullLogger<RecipeScraperService>.Instance);

        var scraped = await scraper.ScrapeRecipeAsync("http://example.com/recipes/apple-pie");

        scraped.Schema!.Name.Should().Be("Apple pie");
        scraped.PageUrl.Should().Be(new Uri("http://www.example.com/desserts/fall/apple-pie"));
    }

    [Fact]
    public async Task ScrapeRecipeAsync_reports_the_url_asked_for_when_nothing_redirected()
    {
        await using var server = new CannedServer(_ => Ok(Page));
        using var fetcher = new SafeRecipeFetcher(server.Connect);
        var scraper = new RecipeScraperService(fetcher, NullLogger<RecipeScraperService>.Instance);

        var scraped = await scraper.ScrapeRecipeAsync("http://example.com/recipes/apple-pie");

        scraped.PageUrl.Should().Be(new Uri("http://example.com/recipes/apple-pie"));
    }

    [Theory]
    [InlineData("http://169.254.169.254/latest/meta-data")]
    [InlineData("http://100.64.0.1/admin")]
    [InlineData("http://[fd00::1]/secret")]
    [InlineData("http://127.0.0.1/internal")]
    public async Task ScrapeRecipeAsync_blocks_redirect_to_non_public_address(string redirectTarget)
    {
        await using var server = new CannedServer(_ =>
            $"HTTP/1.1 302 Found\r\nLocation: {redirectTarget}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        using var fetcher = new SafeRecipeFetcher(server.Connect);
        var scraper = new RecipeScraperService(fetcher, NullLogger<RecipeScraperService>.Instance);

        var act = () => scraper.ScrapeRecipeAsync("http://example.com/recipes/apple-pie");

        await act.Should().ThrowAsync<RecipeFetchException>().WithMessage("*internal networks*");
        server.Requests.Should().Be(1, "the internal redirect hop must be refused before connecting");
    }

    private sealed class CannedServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _loop;
        private int _requests;

        public int Requests => Volatile.Read(ref _requests);

        public CannedServer(Func<int, string> respond)
        {
            _listener.Start();
            _loop = Task.Run(async () =>
            {
                while (!_stop.IsCancellationRequested)
                {
                    TcpClient client;
                    try { client = await _listener.AcceptTcpClientAsync(_stop.Token); }
                    catch (OperationCanceledException) { return; }
                    var n = Interlocked.Increment(ref _requests) - 1;
                    using (client)
                    {
                        var stream = client.GetStream();
                        await ReadRequestHeadAsync(stream);
                        try { await stream.WriteAsync(Encoding.UTF8.GetBytes(respond(n)), _stop.Token); }
                        catch (IOException) { }
                        catch (OperationCanceledException) { return; }
                    }
                }
            });
        }

        private static async Task ReadRequestHeadAsync(NetworkStream stream)
        {
            var seen = new List<byte>();
            var one = new byte[1];
            while (await stream.ReadAsync(one.AsMemory(0, 1)) == 1)
            {
                seen.Add(one[0]);
                if (seen.Count >= 4 && seen[^4] == '\r' && seen[^3] == '\n' && seen[^2] == '\r' && seen[^1] == '\n') return;
            }
        }

        public async ValueTask<Stream> Connect(SocketsHttpConnectionContext context, CancellationToken ct)
        {
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
            await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, ((IPEndPoint)_listener.LocalEndpoint).Port), ct);
            return new NetworkStream(socket, ownsSocket: true);
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            _listener.Stop();
            try { await _loop; } catch (OperationCanceledException) { }
        }
    }
}
