namespace NodeX.Core.Audio;

/// <summary>
/// Transmit microphone noise reduction level.
/// </summary>
public enum MicNoiseReductionMode
{
    /// <summary>No device noise suppressor and no in-app noise gate/spectral denoiser.</summary>
    Off = 0,

    /// <summary>Device-native noise suppressor (where available) plus adaptive noise-floor gate and voice bandpass.</summary>
    Standard = 1,

    /// <summary>In-app impulse noise blanker, spectral voice isolator, and voice-aware gate (bypasses device suppressor to avoid double-processing).</summary>
    Strong = 2
}

/// <summary>
/// Resolves the effective transmit noise-reduction mode and ensures device-native noise suppression
/// never stacks on top of the in-app spectral voice isolator.
/// </summary>
public static class MicNoiseReductionPolicy
{
    /// <summary>Clamps an untrusted enum value to a valid <see cref="MicNoiseReductionMode"/>, defaulting to <see cref="MicNoiseReductionMode.Standard"/>.</summary>
    public static MicNoiseReductionMode Sanitize(MicNoiseReductionMode mode) =>
        mode is MicNoiseReductionMode.Off or MicNoiseReductionMode.Standard or MicNoiseReductionMode.Strong
            ? mode
            : MicNoiseReductionMode.Standard;

    /// <summary>
    /// Computes the active mode given the user's configured mode and whether the device is currently in a car.
    /// An explicit <see cref="MicNoiseReductionMode.Off"/> is never overridden.
    /// In a car noise reduction is <see cref="MicNoiseReductionMode.Off"/> unless the user chose Strong for the car:
    /// that is the 1.37 transmit path (no device effects, high-pass and automatic gain only), the last version
    /// before the "keys from Android Auto but nobody hears me" reports.
    /// </summary>
    public static MicNoiseReductionMode ResolveEffective(
        MicNoiseReductionMode configured,
        bool inCar,
        bool strongInCar)
    {
        var clean = Sanitize(configured);
        if (clean == MicNoiseReductionMode.Off) return MicNoiseReductionMode.Off;
        if (inCar) return strongInCar ? MicNoiseReductionMode.Strong : MicNoiseReductionMode.Off;
        return clean;
    }

    /// <summary>
    /// Returns true only for <see cref="MicNoiseReductionMode.Standard"/> so device-native noise suppression
    /// is never stacked with the in-app spectral denoiser in <see cref="MicNoiseReductionMode.Strong"/>.
    /// </summary>
    public static bool ShouldUseDeviceNoiseSuppressor(MicNoiseReductionMode effective) =>
        effective == MicNoiseReductionMode.Standard;
}
