namespace TabPanel;

/// <summary>Tracks failed pairing attempts independently for each persistent device ID.</summary>
internal sealed class PairingAttemptLimiter
{
    const int MaxAttempts = 5;
    static readonly TimeSpan Window = TimeSpan.FromSeconds(60);
    readonly Dictionary<string, List<DateTime>> _failures = new(StringComparer.OrdinalIgnoreCase);

    public bool IsLocked(string deviceId, DateTime now)
    {
        if (!_failures.TryGetValue(deviceId, out var failures)) return false;
        failures.RemoveAll(t => now - t >= Window);
        if (failures.Count == 0) _failures.Remove(deviceId);
        return failures.Count >= MaxAttempts;
    }

    public void RegisterFailure(string deviceId, DateTime now)
    {
        if (!_failures.TryGetValue(deviceId, out var failures))
            _failures[deviceId] = failures = new List<DateTime>();
        failures.RemoveAll(t => now - t >= Window);
        failures.Add(now);
    }

    public void Clear(string deviceId) => _failures.Remove(deviceId);

    public void ClearAll() => _failures.Clear();
}
