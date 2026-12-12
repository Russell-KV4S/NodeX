using System;
using System.Threading;
using System.Threading.Tasks;
using Android.Content;
using Android.Media;
using NodeX.Core;
using NodeX.Core.Diagnostics;

namespace NodeX.UI.Android;

/// <summary>
/// Moves the audio from the loudspeaker to a Bluetooth headset for one over keyed from its button, so the headset's
/// microphone is the one recorded, and moves it back when disposed. If the headset's audio link drops in between (the
/// headset went away, or its button was taken as "hang up"), the transmitter is released.
/// </summary>
public sealed class HeadsetMicLoan : BroadcastReceiver, IDisposable
{
    private const int ConnectTimeoutMs = 2500;
    private const int SettleMs = 300;   // the beep that says "talk now" comes after this

    private readonly Context _context;
    private readonly TaskCompletionSource _connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _choice;
    private int _done;

    private HeadsetMicLoan(Context context) => _context = context;

    /// <summary>Returns null, leaving the route alone, when no Bluetooth headset microphone can be used.</summary>
    /// <param name="name">Only switch if the headset has this Bluetooth name (a button's own speaker mic).</param>
    public static async Task<IDisposable?> TryTakeAsync(Context context, string? name = null)
    {
        try
        {
            if (context.GetSystemService(Context.AudioService) is not AudioManager am || !HasHeadsetMic(am, name)) return null;

            var loan = new HeadsetMicLoan(context);
            var filter = new IntentFilter(AudioManager.ActionScoAudioStateUpdated);
            if (OperatingSystem.IsAndroidVersionAtLeast(33))
                context.RegisterReceiver(loan, filter, ReceiverFlags.NotExported);
            else
                context.RegisterReceiver(loan, filter);

            bool switched = AndroidAudioRoute.SetSpeaker(context, false);
            loan._choice = AndroidAudioRoute.Choice;
            if (!switched)
            {
                loan.Dispose();
                return null;
            }
            if (!OperatingSystem.IsAndroidVersionAtLeast(31))
            {
#pragma warning disable CA1422 // legacy SCO API for API < 31
                am.StartBluetoothSco();
                am.BluetoothScoOn = true;
#pragma warning restore CA1422
            }

            bool up = await Task.WhenAny(loan._connected.Task, Task.Delay(ConnectTimeoutMs)).ConfigureAwait(false)
                      == loan._connected.Task;
            await Task.Delay(SettleMs).ConfigureAwait(false);
            DiagnosticLog.Default.Info("headset", $"headset microphone for this over (audio link reported up: {up})");
            return loan;
        }
        catch (Exception ex)
        {
            DiagnosticLog.Default.Info("headset", $"could not switch to the headset microphone: {ex.Message}");
            return null;
        }
    }

    private static bool HasHeadsetMic(AudioManager am, string? name)
    {
        bool Matches(AudioDeviceInfo d) => d.Type == AudioDeviceType.BluetoothSco
            && (name == null || string.Equals(d.ProductName, name, StringComparison.OrdinalIgnoreCase));

        if (OperatingSystem.IsAndroidVersionAtLeast(31))
        {
            foreach (var d in am.AvailableCommunicationDevices)
                if (Matches(d)) return true;
            return false;
        }
#pragma warning disable CA1422
        if (!am.IsBluetoothScoAvailableOffCall) return false;
#pragma warning restore CA1422
        foreach (var d in am.GetDevices(GetDevicesTargets.Outputs) ?? [])
            if (Matches(d)) return true;
        return false;
    }

    public override void OnReceive(Context? context, Intent? intent)
    {
        // The broadcast is sticky: registering delivers the current state, so only a drop after "connected" counts.
        var state = (ScoAudioState)(intent?.GetIntExtra(AudioManager.ExtraScoAudioState, -1) ?? -1);
        if (state == ScoAudioState.Connected) _connected.TrySetResult();
        else if (state == ScoAudioState.Disconnected && _connected.Task.IsCompleted && Volatile.Read(ref _done) == 0)
        {
            _ = Task.Run(() => MediaKeyTransmit.UnkeyAsync(AppServices.Runtime));
            _ = Task.Run(() => ButtonTransmit.ReleaseAsync(AppServices.Runtime));
        }
    }

    public new void Dispose()
    {
        if (Interlocked.Exchange(ref _done, 1) != 0) return;
        try
        {
            _context.UnregisterReceiver(this);
            if (!OperatingSystem.IsAndroidVersionAtLeast(31)
                && _context.GetSystemService(Context.AudioService) is AudioManager am)
            {
#pragma warning disable CA1422
                am.BluetoothScoOn = false;
                am.StopBluetoothSco();
#pragma warning restore CA1422
            }
            // Back to the loudspeaker, unless the route was chosen again meanwhile (speaker button, link ended, car).
            if (AndroidAudioRoute.Choice == _choice && !CarSession.Active)
                AndroidAudioRoute.SetSpeaker(_context, true);
        }
        catch (Exception ex)
        {
            DiagnosticLog.Default.Info("headset", $"could not restore the loudspeaker: {ex.Message}");
        }
    }
}
