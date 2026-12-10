using System.Net;
using NodeX.Core;
using Xunit;

namespace NodeX.Core.Tests;

public class KeyedNodesTests
{
    // Two rows in the shape the live page used on 2026-12-09.
    private const string Page = """
        <table><thead><tr><th>Node</th><th>Connected Nodes</th></tr></thead><tbody>
        <tr> <td><a href="/stats/62810">62810</a></td> <td><a target="_blank" href="/stats/62810/networkMap">Bubble</a></td>
             <td><a href="/stats/byCallsign?callsign=KJ4SI">KJ4SI</td> <td>147.255</td> <td>94.8hz</td> <td>petros</td>
             <td> <a href="/stats/41970">41970</a> <a href="/stats/591275">591275</a> </td> </tr>
        <tr> <td><a href="/stats/607931">607931</a></td> <td></td> <td> </td> </tr>
        </tbody></table>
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

    [Fact]
    public async Task A_network_failure_is_ignored()
    {
        var keyed = new KeyedNodes(new HttpClient(new Fake(() => throw new HttpRequestException("offline"))));
        await keyed.RefreshAsync();
        Assert.False(keyed.IsActive("62810"));
    }
}
