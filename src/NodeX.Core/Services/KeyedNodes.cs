using System.Net.Http.Headers;
using System.Text.RegularExpressions;

namespace NodeX.Core;

/// <summary>
/// Which public nodes are in use, from the stats site's "Keyed Nodes" page: one request covers the whole network.
/// A node counts as active when it is listed as keyed, or is linked to a node that is. The page is a snapshot and
/// conversations have gaps, so a node stays active for <see cref="Hold"/> after it was last seen.
/// <para>
/// This reads a web page, not a documented API, so its shape can change. A failed or unreadable fetch is ignored:
/// the marks then simply expire. The stats site is rate limited, so repeat calls inside
/// <see cref="MinInterval"/> make no request.
/// </para>
/// </summary>
public sealed partial class KeyedNodes
{
    private readonly HttpClient _http;
    private readonly Func<DateTime> _utcNow;
    private readonly Dictionary<string, DateTime> _lastSeen = [];
    private readonly Lock _lock = new();
    private DateTime _nextFetch = DateTime.MinValue;

    public KeyedNodes(HttpClient? httpClient = null, Func<DateTime>? utcNow = null)
    {
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    /// <summary>The page; change only for tests.</summary>
    public string Endpoint { get; set; } = "https://stats.allstarlink.org/stats/keyed";

    /// <summary>The shortest gap between two requests.</summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(55);

    /// <summary>How long a node stays active after it was last seen in use.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromMinutes(3);

    public bool IsActive(string node)
    {
        lock (_lock) return _lastSeen.TryGetValue(node, out var seen) && _utcNow() - seen < Hold;
    }

    /// <summary>Fetches the page if one is due. Never throws.</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            if (_utcNow() < _nextFetch) return;
            _nextFetch = _utcNow() + MinInterval;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Endpoint);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("NodeX", "1.0"));
            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return;
            var active = Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));

            lock (_lock)
            {
                DateTime now = _utcNow();
                foreach (string node in active) _lastSeen[node] = now;
                foreach (string old in _lastSeen.Where(p => now - p.Value >= Hold).Select(p => p.Key).ToList())
                    _lastSeen.Remove(old);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or RegexMatchTimeoutException)
        {
            // Offline or slow: try again next time.
        }
    }

    [GeneratedRegex("<tr[^>]*>(.*?)</tr>", RegexOptions.Singleline | RegexOptions.IgnoreCase, 2000)]
    private static partial Regex Row();

    [GeneratedRegex("href=\"/stats/(\\d{1,7})(?:/networkMap)?\"", RegexOptions.None, 2000)]
    private static partial Regex NodeLink();

    /// <summary>Every node in the table: each row's keyed node and the nodes listed as connected to it.</summary>
    internal static HashSet<string> Parse(string html)
    {
        var nodes = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match row in Row().Matches(html))
            foreach (Match link in NodeLink().Matches(row.Groups[1].Value))
                nodes.Add(link.Groups[1].Value);
        return nodes;
    }
}
