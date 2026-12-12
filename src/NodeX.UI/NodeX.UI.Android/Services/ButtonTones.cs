using System;
using Android.Media;

namespace NodeX.UI.Android;

/// <summary>"Talk now" and "off air" beeps for a speaker-mic button: its user isn't looking at the screen.</summary>
internal static class ButtonTones
{
    private static ToneGenerator? _tone;

    public static void Play(bool keyed)
    {
        try
        {
            _tone ??= new ToneGenerator(global::Android.Media.Stream.Music, 70);
            _tone.StartTone(keyed ? Tone.PropBeep : Tone.PropAck, keyed ? 150 : 250);
        }
        catch (Exception) { /* the on-screen state still shows it */ }
    }
}
