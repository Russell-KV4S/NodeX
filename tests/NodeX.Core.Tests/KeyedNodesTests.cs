using System.Net;
using NodeX.Core;
using Xunit;

namespace NodeX.Core.Tests;

public class KeyedNodesTests
{
    // The shape the live feed used on 2026-12-27: node numbers as numbers, links as strings.
    private const string Page = """
        {"generated_at":"2026-12-27T16:51:55Z","count":2,"nodes":[
        {"node":62810,"callsign":"KJ4SI","links":["41970","591275","N9BYI"]},
        {"node":607931,"callsign":"","links":[]}]}
        """;

    private sealed class Fake(Func<HttpResponseMessage> reply) : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(reply());
        }
    }

    [Fact]
    public void Parse_takes_keyed_nodes_and_their_links()
    {
        Assert.Equal(["41970", "591275", "607931", "62810"], KeyedNodes.Parse(Page).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Active_is_held_then_expires_and_requests_are_spaced()
    {
        DateTime now = new(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        var status = HttpStatusCode.OK;
        var fake = new Fake(() => new HttpResponseMessage(status) { Content = new StringContent(Page) });
        var keyed = new KeyedNodes(new HttpClient(fake), () => now);

        await keyed.RefreshAsync();
        await keyed.RefreshAsync();
        Assert.Equal(1, fake.Calls);
        Assert.True(keyed.IsActive("41970"));
        Assert.False(keyed.IsActive("2000"));

        status = HttpStatusCode.TooManyRequests;
        now += TimeSpan.FromMinutes(2);
        await keyed.RefreshAsync();
        Assert.True(keyed.IsActive("41970"));

        now += TimeSpan.FromMinutes(2);
        Assert.False(keyed.IsActive("41970"));
    }

    [Theory]
    [InlineData("<html><tbody id=\"keyed-body\"></tbody></html>")]
    [InlineData("[]")]
    [InlineData("{\"error\":\"busy\"}")]
    public async Task An_unreadable_reply_is_ignored(string body)
    {
        var keyed = new KeyedNodes(new HttpClient(new Fake(() =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) })));
        await keyed.RefreshAsync();
        Assert.False(keyed.IsActive("62810"));
    }

    [Fact]
    public async Task A_network_failure_is_ignored()
    {
        var keyed = new KeyedNodes(new HttpClient(new Fake(() => throw new HttpRequestException("offline"))));
        await keyed.RefreshAsync();
        Assert.False(keyed.IsActive("62810"));
    }
}
