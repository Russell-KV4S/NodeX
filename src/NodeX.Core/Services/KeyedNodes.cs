using System.Net.Http.Headers;
using System.Text.Json;

namespace NodeX.Core;

/// <summary>
/// Which public nodes are in use, from AllStarLink's keyed-node feed: one request covers the whole network.
/// A node counts as active when it is listed as keyed, or is linked to a node that is. The feed is a snapshot and
/// conversations have gaps, so a node stays active for <see cref="Hold"/> after it was last seen.
/// <para>
/// This is the feed behind AllStarLink's own "Keyed Nodes" page, and its shape can change. A failed or unreadable
/// fetch is ignored: the marks then simply expire. The server is rate limited, so repeat calls inside
/// <see cref="MinInterval"/> make no request.
/// </para>
/// </summary>
public sealed class KeyedNodes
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

    /// <summary>The feed; change only for tests.</summary>
    public string Endpoint { get; set; } = "https://api.allstarlink.org/v1/stats/keyed";

    /// <summary>The shortest gap between two requests.</summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(55);

    /// <summary>How long a node stays active after it was last seen in use.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromMinutes(3);

    public bool IsActive(string node)
    {
        lock (_lock) return _lastSeen.TryGetValue(node, out var seen) && _utcNow() - seen < Hold;
    }

    /// <summary>Fetches the feed if a fetch is due. Never throws.</summary>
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
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or JsonException)
        {
            // Offline or slow: try again next time.
        }
    }

    /// <summary>Every node in the feed: each keyed node and the nodes listed as connected to it.</summary>
    internal static HashSet<string> Parse(string json)
    {
        var nodes = new HashSet<string>(StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("nodes", out var list) || list.ValueKind != JsonValueKind.Array)
            return nodes;

        foreach (var entry in list.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object) continue;
            if (entry.TryGetProperty("node", out var node)) Add(node);
            if (entry.TryGetProperty("links", out var links) && links.ValueKind == JsonValueKind.Array)
                foreach (var link in links.EnumerateArray()) Add(link);
        }
        return nodes;

        // Node numbers come as numbers or strings; links also name direct clients by callsign, which are skipped.
        void Add(JsonElement value)
        {
            string text = value.ValueKind switch
            {
                JsonValueKind.Number => value.GetRawText(),
                JsonValueKind.String => value.GetString() ?? "",
                _ => ""
            };
            if (text.Length is >= 1 and <= 7 && text.All(char.IsAsciiDigit)) nodes.Add(text);
        }
    }
}
