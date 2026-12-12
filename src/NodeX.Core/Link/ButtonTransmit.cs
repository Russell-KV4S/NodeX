namespace NodeX.Core;

/// <summary>
/// Keys from a Bluetooth push-to-talk button, optionally switching to the microphone of the speaker mic the button is on
/// first. Switching takes a moment, so a release (or a lost button) that arrives meanwhile must stop the key from ever
/// starting. Pure so it can be tested without hardware.
/// </summary>
public static class ButtonTransmit
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static int _releases;
    private static int _cancels;

    /// <summary>The button went down or up.</summary>
    /// <param name="borrowMic">As for <see cref="MediaKeyTransmit.ToggleAsync"/>; null result = nothing to switch.</param>
    /// <param name="cue">
    /// Only for an over with a borrowed microphone: called with true once on air (the user may now talk) and with false
    /// when it ends.
    /// </param>
    public static async Task HandleAsync(NodePttController ptt, bool pressed, PttSource source,
        Func<Task<IDisposable?>>? borrowMic = null, Action<bool>? cue = null)
    {
        // Counted before waiting for the turn, so a press that is still switching microphones can see it.
        if (!pressed) Interlocked.Increment(ref _releases);
        int releases = Volatile.Read(ref _releases);
        int cancels = Volatile.Read(ref _cancels);

        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!pressed || ptt.IsPttActive || borrowMic == null)
            {
                await ptt.HandleButtonAsync(pressed, source).ConfigureAwait(false);
                return;
            }

            var loan = await borrowMic().ConfigureAwait(false);
            if (cancels != Volatile.Read(ref _cancels)
                || (ptt.Mode == PttMode.Momentary && releases != Volatile.Read(ref _releases)))
            {
                loan?.Dispose();
                return;
            }

            void Ended(bool keyed, PttSource _)
            {
                if (keyed) return;
                ptt.PttStateChanged -= Ended;
                cue?.Invoke(false);
                loan?.Dispose();
            }
            if (loan != null) ptt.PttStateChanged += Ended;

            await ptt.HandleButtonAsync(true, source).ConfigureAwait(false);
            if (loan == null) return;
            if (ptt.IsPttActive) cue?.Invoke(true);
            else
            {
                ptt.PttStateChanged -= Ended;
                loan.Dispose();
            }
        }
        finally { Gate.Release(); }
    }

    /// <summary>Releases any key that came from the button (button or its microphone gone). Safe to call any time.</summary>
    public static async Task ReleaseAsync(NodeRuntime runtime)
    {
        Interlocked.Increment(ref _cancels);
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            foreach (var link in runtime.Links)
            {
                if (link.Ptt.IsPttActive && link.Ptt.CurrentSource == PttSource.BluetoothBle)
                {
                    try { await link.Ptt.SetPttStateAsync(false, PttSource.BluetoothBle).ConfigureAwait(false); }
                    catch (Exception) { /* the link is going away anyway */ }
                }
            }
        }
        finally { Gate.Release(); }
    }
}
