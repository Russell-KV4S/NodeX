namespace NodeX.Core;

/// <summary>
/// Finds the learned press and release messages in the byte stream of a classic Bluetooth (serial) button. A serial
/// link has no packet boundaries: one message can arrive in pieces, or a press and its release in one read, and a
/// missed release would leave the transmitter on. Pure so it can be tested without a button.
/// </summary>
public sealed class SerialPttMatcher
{
    private readonly List<byte> _buffer = [];

    public void Reset() => _buffer.Clear();

    /// <summary>Adds what was read and returns the presses (true) and releases (false) it completed, in order.</summary>
    public IReadOnlyList<bool> Feed(ReadOnlySpan<byte> data, BlePttProfile profile)
    {
        var events = new List<bool>();
        byte[] press = Convert.FromHexString(profile.PressHex);
        byte[] release = Convert.FromHexString(profile.ReleaseHex);
        if (press.Length == 0) return events;

        foreach (byte b in data)
        {
            _buffer.Add(b);
            // Release first: if one message ends with the other, stopping is the safe reading.
            if (EndsWith(release)) { events.Add(false); _buffer.Clear(); }
            else if (EndsWith(press)) { events.Add(true); _buffer.Clear(); }
            else if (_buffer.Count > Math.Max(press.Length, release.Length)) _buffer.RemoveAt(0);
        }
        return events;
    }

    private bool EndsWith(byte[] message)
    {
        if (message.Length == 0 || _buffer.Count < message.Length) return false;
        int start = _buffer.Count - message.Length;
        for (int i = 0; i < message.Length; i++)
            if (_buffer[start + i] != message[i]) return false;
        return true;
    }
}
