using System.Net;
using System.Net.Sockets;
using System.Text;
using NodeX.Core.Aprs;
using NodeX.Core.Settings;

namespace NodeX.Core.Tests;

public class AprsTests
{
    private static readonly DateTimeOffset Start = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = Start;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Location(Clock clock) : ILocationSource
    {
        public TimeSpan? Age = TimeSpan.Zero;   // null = no fix
        public Task<GeoFix?> GetFixAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Age is { } age ? new GeoFix(41.5, -90.5, clock.Now - age) : null);
    }

    [Theory]
    [InlineData(41.5, -90.5, "4130.00N/09030.00W")]
    [InlineData(-33.8688, 151.2093, "3352.13S/15112.56E")]
    [InlineData(5.999999, 0.0, "0600.00N/00000.00E")]   // rounding never gives 60.00 minutes
    public void Position_FormatsAllHemispheres(double lat, double lon, string expected)
    {
        string packet = AprsPacket.Position("N0CALL-7", new GeoFix(lat, lon, Start), AprsSymbol.Person, "hi");
        Assert.Equal($"N0CALL-7>APZNDX,TCPIP*:!{expected}[hi", packet);
    }

    [Fact]
    public void Comment_CannotAddASecondLine()
    {
        Assert.Equal("aN0CALL>X:bad", AprsPacket.CleanComment("a\r\nN0CALL>X:bad|~"));
        Assert.Equal(43, AprsPacket.CleanComment(new string('x', 80)).Length);
    }

    private static (AprsBeacon Beacon, List<string> Sent, Clock Clock, Location Location) Create(
        NodeSettings? settings = null, Func<bool>? online = null)
    {
        var clock = new Clock();
        var location = new Location(clock);
        var sent = new List<string>();
        var s = settings ?? new NodeSettings { AprsEnabled = true, AprsCallsign = "N0CALL-7", NodeNumber = "2000" };
        var beacon = new AprsBeacon(() => s, _ => Task.FromResult<string?>("12345"), online ?? (() => true), location,
            "1.0", (_, _, _, _, _, packet, _) => { sent.Add(packet); return Task.FromResult<string?>(null); }, clock);
        return (beacon, sent, clock, location);
    }

    [Fact]
    public async Task Sends_OncePerInterval()
    {
        var (beacon, sent, clock, _) = Create();
        Assert.True(await beacon.TickAsync());
        clock.Now += TimeSpan.FromMinutes(9);
        Assert.False(await beacon.TickAsync());
        clock.Now += TimeSpan.FromMinutes(1);
        Assert.True(await beacon.TickAsync());
        Assert.Equal(2, sent.Count);
        Assert.EndsWith("[NodeX node 2000", sent[0]);
    }

    [Fact]
    public async Task ShorterInterval_IsStillFiveMinutes()
    {
        var (beacon, _, clock, _) = Create(new NodeSettings { AprsEnabled = true, AprsCallsign = "N0CALL", AprsIntervalMinutes = 1 });
        await beacon.TickAsync();
        clock.Now += TimeSpan.FromMinutes(4);
        Assert.False(await beacon.TickAsync());
    }

    [Fact]
    public async Task NothingSent_WhenDisabledOrOffline()
    {
        var (off, sentOff, _, _) = Create(new NodeSettings { AprsCallsign = "N0CALL" });
        var (offline, sentOffline, _, _) = Create(online: () => false);
        await off.TickAsync();
        await offline.TickAsync();
        Assert.Empty(sentOff);
        Assert.Empty(sentOffline);
    }

    [Fact]
    public async Task OldOrMissingPosition_IsNotSent()
    {
        var (beacon, sent, clock, location) = Create();
        location.Age = TimeSpan.FromMinutes(3);
        await beacon.TickAsync();
        location.Age = null;
        clock.Now += TimeSpan.FromMinutes(2);
        await beacon.TickAsync();
        Assert.Empty(sent);
        Assert.Contains("No current location", beacon.Status);
    }

    [Theory]
    [InlineData("verified", true)]
    [InlineData("unverified", false)]
    public async Task Client_SendsOnlyWhenTheLoginIsVerified(string verdict, bool sends)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var received = new List<string>();
            var server = Task.Run(async () =>
            {
                using var client = await listener.AcceptTcpClientAsync();
                await using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII);
                received.Add((await reader.ReadLineAsync())!);
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"# aprsc\r\n# logresp N0CALL {verdict}, server T2\r\n"));
                while (await reader.ReadLineAsync() is { } line) received.Add(line);
            });

            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            string? error = await AprsIsClient.SendAsync("127.0.0.1", port, "N0CALL", "12345", "1.0", "PACKET");
            await server.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(sends, error == null);
            Assert.Equal("user N0CALL pass 12345 vers NodeX 1.0", received[0]);
            Assert.Equal(sends, received.Contains("PACKET"));
            Assert.DoesNotContain("12345", error ?? "");
        }
        finally { listener.Stop(); }
    }

    [Fact]
    public async Task Passcode_IsNeverInTheSettingsFile()
    {
        string path = Path.Combine(Path.GetTempPath(), "nodex-aprs-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var config = new NodeConfigService(new JsonFileSettingsStore(path), new InMemorySecretStore());
            await config.SetAprsPasscodeAsync("31337");
            var result = await config.SaveAsync(new NodeSettings { NodeNumber = "2000", AprsEnabled = true, AprsCallsign = "n0call-7" }, "pw");
            Assert.True(result.Success);
            string json = await File.ReadAllTextAsync(path);
            Assert.DoesNotContain("31337", json);
            Assert.Contains("N0CALL-7", json);
            Assert.Equal("31337", await config.GetAprsPasscodeAsync());
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Validator_ChecksAprsOnlyWhenEnabled()
    {
        var bad = new NodeSettings { NodeNumber = "2000", AprsIntervalMinutes = 1, AprsServer = "nope" };
        Assert.Empty(NodeSettingsValidator.Validate(bad, "pw"));
        Assert.Equal(3, NodeSettingsValidator.Validate(bad with { AprsEnabled = true }, "pw").Count);
    }
}
