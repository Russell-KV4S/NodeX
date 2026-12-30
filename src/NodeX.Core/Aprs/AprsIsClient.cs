using System.Net.Sockets;
using System.Text;

namespace NodeX.Core.Aprs;

/// <summary>Logs in to an APRS-IS server, sends one packet and disconnects. Nothing received is used but the login reply.</summary>
public static class AprsIsClient
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    /// <summary>Null on success, otherwise a reason fit for the screen (never contains the passcode).</summary>
    public static async Task<string?> SendAsync(string host, int port, string callsign, string passcode, string version,
        string packet, CancellationToken cancellationToken = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(Timeout);
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, limit.Token);
            await using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);

            await WriteLineAsync(stream, $"user {callsign} pass {passcode} vers NodeX {version}", limit.Token);
            while (true)
            {
                string? line = await reader.ReadLineAsync(limit.Token);
                if (line == null) return "The APRS server closed the connection.";
                if (!line.StartsWith("# logresp ", StringComparison.Ordinal)) continue;
                string[] words = line.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
                if (!words.Contains("verified")) return "The APRS server did not accept the callsign and passcode.";
                break;
            }

            await WriteLineAsync(stream, packet, limit.Token);
            // Half-close and let the server finish, so the packet is not lost to a reset.
            client.Client.Shutdown(SocketShutdown.Send);
            try
            {
                using var drain = CancellationTokenSource.CreateLinkedTokenSource(limit.Token);
                drain.CancelAfter(TimeSpan.FromSeconds(2));
                while (await reader.ReadLineAsync(drain.Token) != null) { }
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException) { }
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return "The APRS server did not answer in time.";
        }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            return $"Could not reach the APRS server: {ex.Message}";
        }
    }

    private static async Task WriteLineAsync(Stream stream, string line, CancellationToken cancellationToken)
    {
        await stream.WriteAsync(Encoding.ASCII.GetBytes(line + "\r\n"), cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }
}
