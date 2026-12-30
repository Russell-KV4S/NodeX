namespace NodeX.Core.Settings;

/// <summary>Settings plus the node password, as used at runtime.</summary>
public sealed record NodeConfig(NodeSettings Settings, string? Password)
{
    public IReadOnlyList<SettingsIssue> Issues => NodeSettingsValidator.Validate(Settings, Password);

    /// <summary>True when node number and password are present and all values are valid.</summary>
    public bool IsComplete => Issues.Count == 0;

    /// <summary>Builds the registration configuration; only valid when <see cref="IsComplete"/>.</summary>
    public AslRegistrationConfig ToRegistrationConfig() =>
        new(Settings.NodeNumber, Password ?? "", Settings.IaxPort, Settings.RegistrationUrl);
}

/// <summary>Outcome of <see cref="NodeConfigService.SaveAsync"/>.</summary>
public sealed record SaveResult(bool Success, IReadOnlyList<SettingsIssue> Issues);

/// <summary>
/// Loads and saves the full configuration: settings go to an <see cref="ISettingsStore"/>, the
/// password goes to an <see cref="ISecretStore"/> and is never written to the settings file.
/// </summary>
public sealed class NodeConfigService
{
    private readonly ISettingsStore _settings;
    private readonly ISecretStore _secrets;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public NodeConfigService(ISettingsStore settings, ISecretStore secrets)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _secrets = secrets ?? throw new ArgumentNullException(nameof(secrets));
    }

    /// <summary>Raised after a successful save with the new configuration.</summary>
    public event Action<NodeConfig>? Changed;

    public async Task<NodeConfig> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var settings = NodeSettingsValidator.Normalize(await _settings.LoadAsync(cancellationToken));
            string? password = await _secrets.GetAsync(SecretKeys.NodePassword, cancellationToken);
            return new NodeConfig(settings, password);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Validates, then stores the password securely and the settings as JSON.</summary>
    public async Task<SaveResult> SaveAsync(NodeSettings settings, string password, CancellationToken cancellationToken = default)
    {
        var normalized = NodeSettingsValidator.Normalize(settings);
        var issues = NodeSettingsValidator.Validate(normalized, password);
        if (issues.Count > 0) return new SaveResult(false, issues);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            // Password first: if the secret store fails we have not claimed a configuration was saved. If the settings
            // file then fails, put the old password back, so a reload never pairs the old node number with the new
            // password (2026-11-21 review). A process kill between the two writes can still leave that pair.
            string? previousPassword = await _secrets.GetAsync(SecretKeys.NodePassword, cancellationToken);
            await _secrets.SetAsync(SecretKeys.NodePassword, password, cancellationToken);
            try
            {
                await _settings.SaveAsync(normalized, cancellationToken);
            }
            catch
            {
                try
                {
                    if (previousPassword == null) await _secrets.DeleteAsync(SecretKeys.NodePassword, CancellationToken.None);
                    else await _secrets.SetAsync(SecretKeys.NodePassword, previousPassword, CancellationToken.None);
                }
                catch (Exception) { /* best effort; the original failure is what the caller needs to see */ }
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }

        Changed?.Invoke(new NodeConfig(normalized, password));
        return new SaveResult(true, []);
    }

    /// <summary>The APRS-IS passcode, kept with the other secrets (never in the settings file or an export).</summary>
    public Task<string?> GetAprsPasscodeAsync(CancellationToken cancellationToken = default) =>
        _secrets.GetAsync(SecretKeys.AprsPasscode, cancellationToken);

    public Task SetAprsPasscodeAsync(string passcode, CancellationToken cancellationToken = default) =>
        passcode.Length == 0
            ? _secrets.DeleteAsync(SecretKeys.AprsPasscode, cancellationToken)
            : _secrets.SetAsync(SecretKeys.AprsPasscode, passcode, cancellationToken);

    /// <summary>Forgets the stored password (for example on "sign out").</summary>
    public async Task ClearPasswordAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await _secrets.DeleteAsync(SecretKeys.NodePassword, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }
}
