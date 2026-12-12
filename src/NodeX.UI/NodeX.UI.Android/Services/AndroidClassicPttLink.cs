using System;
using System.Threading;
using System.Threading.Tasks;
using Android.Bluetooth;
using Android.Runtime;
using NodeX.Core.Diagnostics;

namespace NodeX.UI.Android;

/// <summary>
/// A classic Bluetooth push-to-talk button: many speaker mics send a short serial (SPP) message when the button goes
/// down and another when it comes up. This only moves bytes; <see cref="AndroidBlePttTransport"/> owns it.
/// </summary>
internal sealed class AndroidClassicPttLink(Action<byte[]> received, Action<bool, string> connectionChanged)
{
    private const int MessageGapMs = 40;    // bytes closer together than this are one message
    private const int MaxMessage = 256;

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);

    private static readonly Java.Util.UUID SerialPort =
        Java.Util.UUID.FromString(NodeX.Core.BleDeviceInfo.SerialChannel)!;

    private readonly object _gate = new();
    private BluetoothSocket? _socket;
    private string _name = "";
    private volatile bool _isReady;

    public bool IsConnected => _isReady;

    public string? Address { get; private set; }

    public async Task ConnectAsync(BluetoothDevice device, string address, CancellationToken cancellationToken)
    {
        Close(raise: true);
        BluetoothSocket socket;
        try { socket = await OpenAsync(device, secure: true, cancellationToken); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Some accessories only accept an unencrypted serial connection.
            socket = await OpenAsync(device, secure: false, cancellationToken);
        }

        lock (_gate)
        {
            _socket = socket;
            _name = device.Name ?? device.Address ?? address;
            Address = address;
            _isReady = true;
        }
        DiagnosticLog.Default.Info("button", $"classic Bluetooth button connected: {_name}");
        connectionChanged(true, _name);
        new Thread(() => Read(socket)) { IsBackground = true, Name = "NodeX PTT serial" }.Start();
    }

    private async Task<BluetoothSocket> OpenAsync(BluetoothDevice device, bool secure, CancellationToken cancellationToken)
    {
        var socket = (secure
            ? device.CreateRfcommSocketToServiceRecord(SerialPort)
            : device.CreateInsecureRfcommSocketToServiceRecord(SerialPort))
            ?? throw new InvalidOperationException("This phone couldn't open a serial connection to the button.");
        lock (_gate) _socket = socket;   // so Close() can abort a connect that is still waiting

        var connect = Task.Run(socket.Connect, CancellationToken.None);
        var finished = await Task.WhenAny(connect, Task.Delay(ConnectTimeout, cancellationToken));
        if (finished != connect || connect.IsFaulted)
        {
            try { socket.Close(); } catch (Exception) { /* never opened */ }
            _ = connect.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidOperationException("The button didn't accept a serial connection. Is it on, paired and in range?");
        }
        return socket;
    }

    private void Read(BluetoothSocket socket)
    {
        try
        {
            var stream = socket.InputStream!;
            var waiting = (stream as InputStreamInvoker)?.BaseInputStream;
            var buffer = new byte[MaxMessage];
            while (true)
            {
                int count = stream.Read(buffer, 0, buffer.Length);
                if (count <= 0) break;
                while (waiting != null && count < buffer.Length)
                {
                    Thread.Sleep(MessageGapMs);
                    if (waiting.Available() <= 0) break;
                    int more = stream.Read(buffer, count, buffer.Length - count);
                    if (more <= 0) break;
                    count += more;
                }
                lock (_gate) { if (!ReferenceEquals(socket, _socket)) return; }
                received(buffer.AsSpan(0, count).ToArray());
            }
        }
        catch (Exception) { /* closed or out of range */ }

        lock (_gate) { if (!ReferenceEquals(socket, _socket)) return; }
        Close(raise: true);
    }

    public void Close(bool raise)
    {
        BluetoothSocket? socket;
        bool wasReady;
        string name;
        lock (_gate)
        {
            socket = _socket;
            wasReady = _isReady;
            name = _name;
            _socket = null;
            _isReady = false;
            Address = null;
        }
        try { socket?.Close(); } catch (Exception) { /* already gone */ }
        if (raise && wasReady) connectionChanged(false, name);
    }
}
