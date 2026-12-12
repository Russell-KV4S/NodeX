namespace NodeX.Core;

/// <summary>A Bluetooth device offered as a PTT button: BLE, or a paired classic (serial) one.</summary>
public sealed record BleDeviceInfo(string Address, string Name, int Rssi, bool Bonded = false)
{
    /// <summary>Marks the address of a classic Bluetooth button, so it is saved and reconnected as one.</summary>
    public const string ClassicPrefix = "spp:";

    /// <summary>The Serial Port Profile: what a classic button's messages arrive on.</summary>
    public const string SerialChannel = "00001101-0000-1000-8000-00805f9b34fb";

    public static bool IsClassic(string address) => address.StartsWith(ClassicPrefix, StringComparison.OrdinalIgnoreCase);

    public string Display
    {
        get
        {
            string address = IsClassic(Address) ? $"classic {Address[ClassicPrefix.Length..]}" : Address;
            return string.IsNullOrWhiteSpace(Name) ? address : $"{Name} ({address})";
        }
    }
}

/// <summary>
/// What a BLE PTT button sends, learned by the Learn wizard: which characteristic notifies, and the exact bytes for
/// "pressed" and "released". Only this exact pattern keys the transmitter; nothing else a device sends is ever
/// interpreted as PTT.
/// </summary>
public sealed record BlePttProfile(
    string DeviceAddress,
    string DeviceName,
    string CharacteristicUuid,
    string PressHex,
    string ReleaseHex)
{
    /// <summary>False for a button that only sends one packet (no release): it is then treated as a tap.</summary>
    public bool HasRelease => ReleaseHex.Length > 0;

    public bool IsComplete =>
        DeviceAddress.Length > 0 && CharacteristicUuid.Length > 0 && PressHex.Length > 0;

    public bool IsPress(string characteristicUuid, ReadOnlySpan<byte> data) => Matches(characteristicUuid, data, PressHex);

    public bool IsRelease(string characteristicUuid, ReadOnlySpan<byte> data) =>
        HasRelease && Matches(characteristicUuid, data, ReleaseHex);

    private bool Matches(string characteristicUuid, ReadOnlySpan<byte> data, string hex) =>
        string.Equals(characteristicUuid, CharacteristicUuid, StringComparison.OrdinalIgnoreCase)
        && hex.Length > 0
        && string.Equals(Convert.ToHexString(data), hex, StringComparison.OrdinalIgnoreCase);

    public static string ToHex(ReadOnlySpan<byte> data) => Convert.ToHexString(data);
}
