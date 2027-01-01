using NodeX.Core.Diagnostics;
using NodeX.Core.Settings;

namespace NodeX.Core.Aprs;

/// <summary>Supplies one fresh position on request; null when there is none (off, not permitted, no signal).</summary>
public interface ILocationSource
{
    Task<GeoFix?> GetFixAsync(CancellationToken cancellationToken = default);
}

/// <summary>Sends one packet; null on success, else the reason.</summary>
public delegate Task<string?> AprsSender(string host, int port, string callsign, string passcode, string version,
    string packet, CancellationToken cancellationToken);

/// <summary>
/// The send-only position beacon (§4.12). Sends only while enabled and the node is registered or linked, never more
/// often than the interval (5 minutes at least), and never an old position. The log holds no coordinates or passcode.
/// </summary>
public sealed class AprsBeacon : IAsyncDisposable
{
    public static readonly TimeSpan MaxFixAge = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan NoFixRetry = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(30);

    private readonly Func<NodeSettings> _settings;
    private readonly Func<CancellationToken, Task<string?>> _passcode;
    private readonly Func<bool> _online;
    private readonly Func<string?> _linkedNode;
    private readonly ILocationSource _location;
    private readonly string _version;
    private readonly AprsSender _send;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private DateTimeOffset _notBefore = DateTimeOffset.MinValue;
    private DateTimeOffset? _lastAttempt;
    private Task? _loop;

    public AprsBeacon(Func<NodeSettings> settings, Func<CancellationToken, Task<string?>> passcode, Func<bool> online,
        ILocationSource location, string version, AprsSender? send = null, TimeProvider? time = null,
        Func<string?>? linkedNode = null)
    {
        _settings = settings;
        _passcode = passcode;
        _online = online;
        _linkedNode = linkedNode ?? (() => null);
        _location = location;
        _version = version.Replace(' ', '-');
        _send = send ?? AprsIsClient.SendAsync;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The last result and when it happened; empty before the first attempt.</summary>
    public string Status { get; private set; } = "";

    public void Start() => _loop ??= Task.Run(async () =>
    {
        using var timer = new PeriodicTimer(PollEvery);
        try
        {
            do
            {
                try { await TickAsync(_stop.Token); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Report($"Beacon failed: {ex.Message}");
                }
            }
            while (await timer.WaitForNextTickAsync(_stop.Token));
        }
        catch (OperationCanceledException) { }
    });

    /// <summary>Sends a beacon if one is due. Returns true when one was sent.</summary>
    public async Task<bool> TickAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var s = _settings();
            if (!s.AprsEnabled || !_online()) return false;

            var now = _time.GetUtcNow();
            var interval = TimeSpan.FromMinutes(Math.Clamp(s.AprsIntervalMinutes,
                NodeSettings.AprsMinIntervalMinutes, NodeSettings.AprsMaxIntervalMinutes));
            if (now < _notBefore || (_lastAttempt is { } last && now - last < interval)) return false;

            string? passcode = await _passcode(cancellationToken);
            if (!AprsPacket.IsValidCallsign(s.AprsCallsign) || !AprsPacket.IsValidPasscode(passcode)
                || !AprsPacket.TryParseServer(s.AprsServer, out string host, out int port))
                return false;

            var fix = await _location.GetFixAsync(cancellationToken);
            now = _time.GetUtcNow();
            if (fix == null || now - fix.Time > MaxFixAge)
            {
                _notBefore = now + NoFixRetry;
                Report("No current location. Check that location is on and NodeX is allowed to use it, then open NodeX.");
                return false;
            }

            _lastAttempt = now;
            // Read only when a beacon is due: a link change shows on the next one and never adds a send.
            string comment = AprsPacket.Comment(s.AprsComment, s.AprsAddLinkedNode, s.NodeNumber, _linkedNode());
            string packet = AprsPacket.Position(s.AprsCallsign, fix, s.AprsSymbol, comment);
            string? error = await _send(host, port, s.AprsCallsign, passcode!, _version, packet, cancellationToken);
            Report(error ?? "Position sent.");
            return error == null;
        }
        finally
        {
            _gate.Release();
        }
    }

    private void Report(string message)
    {
        if (!Status.EndsWith(message, StringComparison.Ordinal)) DiagnosticLog.Default.Info("aprs", message);
        Status = $"{_time.GetLocalNow():t}: {message}";
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        if (_loop != null) await _loop;
    }
}
