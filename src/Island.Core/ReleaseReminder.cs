namespace Island.Core;

public sealed record ReleaseReminderSettings(bool Enabled = true, string? LastNotified = null);

public sealed class ReleaseReminder
{
    private const string FileName = "release-reminder.json";
    private readonly Action<string, ReleaseReminderSettings> _write;
    private ReleaseReminderSettings _state;
    public bool Enabled => _state.Enabled;

    public ReleaseReminder(Func<string, ReleaseReminderSettings?> read, Action<string, ReleaseReminderSettings> write)
    {
        _write = write;
        try { _state = read(FileName) ?? new(); }
        catch (Exception) { _state = new(); }
    }

    public void SetEnabled(bool enabled)
    {
        var next = _state with { Enabled = enabled };
        _write(FileName, next);
        _state = next;
    }

    public bool Notify(Version current, Version candidate, Action<Version> show)
    {
        if (!Enabled || candidate <= current ||
            (Version.TryParse(_state.LastNotified, out var seen) && candidate <= seen)) return false;
        show(candidate);
        _state = _state with { LastNotified = candidate.ToString() };
        _write(FileName, _state);
        return true;
    }

    public async Task RunAsync(Func<CancellationToken, Task> check, CancellationToken cancellation)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), cancellation);
            using var interval = new PeriodicTimer(TimeSpan.FromHours(6));
            do
            {
                if (!Enabled) continue;
                try { await check(cancellation); }
                catch (Exception) when (!cancellation.IsCancellationRequested)
                {
                    // Automatic checks are best effort. Manual checks report connectivity and credential errors.
                }
            } while (await interval.WaitForNextTickAsync(cancellation));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
    }
}
