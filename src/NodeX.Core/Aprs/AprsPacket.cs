using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NodeX.Core.Aprs;

public enum AprsSymbol { Person, Car, House }

/// <summary>A position fix, in decimal degrees.</summary>
public sealed record GeoFix(double Latitude, double Longitude, DateTimeOffset Time);

/// <summary>Formatting for the send-only position beacon (§4.12).</summary>
public static partial class AprsPacket
{
    /// <summary>Experimental destination address.</summary>
    public const string Destination = "APZNDX";

    public const int MaxCommentLength = 43;

    [GeneratedRegex("^[A-Z0-9]{3,6}(-[A-Z0-9]{1,2})?$")]
    private static partial Regex CallsignPattern();

    public static bool IsValidCallsign(string? callsign) => callsign != null && CallsignPattern().IsMatch(callsign);

    public static bool IsValidPasscode(string? passcode) =>
        int.TryParse(passcode, NumberStyles.None, CultureInfo.InvariantCulture, out int code) && code is >= 0 and <= 32767;

    /// <summary>Splits "host:port".</summary>
    public static bool TryParseServer(string? server, out string host, out int port)
    {
        host = "";
        port = 0;
        string text = (server ?? "").Trim();
        int colon = text.LastIndexOf(':');
        if (colon <= 0 || !int.TryParse(text[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out port)) return false;
        host = text[..colon];
        return port is >= 1 and <= 65535 && Uri.CheckHostName(host) != UriHostNameType.Unknown;
    }

    /// <summary>Printable ASCII only (no line breaks, which would inject a second packet), at most 43 characters.</summary>
    public static string CleanComment(string? comment)
    {
        var clean = new StringBuilder();
        foreach (char c in comment ?? "")
            if (c is >= ' ' and < (char)127 and not '|' and not '~') clean.Append(c);
        string text = clean.ToString().Trim();
        return text.Length > MaxCommentLength ? text[..MaxCommentLength] : text;
    }

    /// <summary>
    /// The comment for one beacon. With <paramref name="addLinkedNode"/>, <paramref name="linkedNode"/> (the public node
    /// the user transmits to; null when there is none) is appended, and only the user's text is shortened to make room.
    /// The user's own node number is never sent while the option is on.
    /// </summary>
    public static string Comment(string? userComment, bool addLinkedNode, string nodeNumber, string? linkedNode)
    {
        string user = CleanComment(userComment);
        if (!addLinkedNode) return user.Length > 0 ? user : $"NodeX node {nodeNumber}";
        if (string.IsNullOrEmpty(linkedNode)) return user.Length > 0 ? user : "NodeX";

        string node = $"NodeX listening ASL-{linkedNode}";
        int room = Math.Max(0, MaxCommentLength - node.Length - 1);
        if (user.Length > room) user = user[..room].TrimEnd();
        return user.Length > 0 ? $"{user} {node}" : node;
    }

    public static string Position(string callsign, GeoFix fix, AprsSymbol symbol, string? comment)
    {
        char code = symbol switch { AprsSymbol.Car => '>', AprsSymbol.House => '-', _ => '[' };
        return $"{callsign}>{Destination},TCPIP*:!{Coordinate(fix.Latitude, 2, 'N', 'S')}/" +
               $"{Coordinate(fix.Longitude, 3, 'E', 'W')}{code}{CleanComment(comment)}";
    }

    // Degrees and decimal minutes (DDMM.mm). Worked in hundredths of a minute so rounding never gives "60.00".
    private static string Coordinate(double value, int degreeDigits, char positive, char negative)
    {
        long hundredths = (long)Math.Round(Math.Abs(value) * 6000, MidpointRounding.AwayFromZero);
        string degrees = (hundredths / 6000).ToString(CultureInfo.InvariantCulture).PadLeft(degreeDigits, '0');
        string minutes = (hundredths % 6000 / 100.0).ToString("00.00", CultureInfo.InvariantCulture);
        return degrees + minutes + (value < 0 ? negative : positive);
    }
}
