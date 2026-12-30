using System;
using System.Threading;
using System.Threading.Tasks;
using Android.Content;
using Android.Locations;
using Android.OS;
using NodeX.Core.Aprs;

namespace NodeX.UI.Android;

/// <summary>
/// One fresh position on request for the APRS beacon (§4.12), so the receiver runs only while a beacon is due.
/// Uses the platform LocationManager (no Google Play services).
/// </summary>
public sealed class AndroidLocationSource(Context context) : ILocationSource
{
    private static readonly TimeSpan PerProvider = TimeSpan.FromSeconds(25);

    public static bool PermissionGranted(Context context) =>
        context.CheckSelfPermission(global::Android.Manifest.Permission.AccessFineLocation) == global::Android.Content.PM.Permission.Granted
        || context.CheckSelfPermission(global::Android.Manifest.Permission.AccessCoarseLocation) == global::Android.Content.PM.Permission.Granted;

    private const string Prefs = "nodex_prefs", ConsentKey = "aprs_location_consent";

    /// <summary>Whether the user agreed to the APRS location disclosure on this device.</summary>
    public static bool Consented(Context context) =>
        context.GetSharedPreferences(Prefs, FileCreationMode.Private)?.GetBoolean(ConsentKey, false) == true;

    public static void SetConsented(Context context) =>
        context.GetSharedPreferences(Prefs, FileCreationMode.Private)?.Edit()?.PutBoolean(ConsentKey, true)?.Apply();

    public async Task<GeoFix?> GetFixAsync(CancellationToken cancellationToken = default)
    {
        if (!Consented(context) || !PermissionGranted(context)) return null;
        if (context.GetSystemService(Context.LocationService) is not LocationManager manager) return null;

        string[] providers = OperatingSystem.IsAndroidVersionAtLeast(31)
            ? [LocationManager.FusedProvider, LocationManager.GpsProvider, LocationManager.NetworkProvider]
            : [LocationManager.GpsProvider, LocationManager.NetworkProvider];
        foreach (string provider in providers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!manager.IsProviderEnabled(provider)) continue;
                var location = await RequestAsync(manager, provider, cancellationToken);
                if (location == null) continue;
                var age = TimeSpan.FromTicks((SystemClock.ElapsedRealtimeNanos() - location.ElapsedRealtimeNanos) / 100);
                return new GeoFix(location.Latitude, location.Longitude, DateTimeOffset.UtcNow - age);
            }
            catch (Java.Lang.Exception ex)   // e.g. only approximate location is allowed, so GPS refuses
            {
                global::Android.Util.Log.Warn("NodeX", $"Location from {provider} failed: {ex.Message}");
            }
        }
        return null;
    }

    private async Task<Location?> RequestAsync(LocationManager manager, string provider, CancellationToken cancellationToken)
    {
        var done = new TaskCompletionSource<Location?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var listener = new Listener(done);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(PerProvider);
        using var signal = new CancellationSignal();
        using var registration = limit.Token.Register(() => done.TrySetResult(null));

        if (OperatingSystem.IsAndroidVersionAtLeast(30))
            manager.GetCurrentLocation(provider, signal, context.MainExecutor!, listener);
        else
#pragma warning disable CA1422 // the only one-shot request below API 30
            manager.RequestSingleUpdate(provider, listener, Looper.MainLooper);
#pragma warning restore CA1422
        try
        {
            return await done.Task;
        }
        finally
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(30)) signal.Cancel();
            else manager.RemoveUpdates(listener);
        }
    }

    private sealed class Listener(TaskCompletionSource<Location?> done)
        : Java.Lang.Object, ILocationListener, Java.Util.Functions.IConsumer
    {
        public void Accept(Java.Lang.Object? t) => done.TrySetResult(t as Location);
        public void OnLocationChanged(Location location) => done.TrySetResult(location);
        public void OnProviderDisabled(string provider) => done.TrySetResult(null);
        public void OnProviderEnabled(string provider) { }
        public void OnStatusChanged(string? provider, Availability status, Bundle? extras) { }
    }
}
