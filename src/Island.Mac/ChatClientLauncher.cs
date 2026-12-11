using System.Diagnostics;

namespace Island.Mac;

/// <summary>One launch at a time across the message cards, with a short cooldown after completion.</summary>
internal sealed class ChatClientLauncher
{
    private readonly Func<string, string, Task> _launch;
    private readonly Func<TimeSpan> _clock;
    private readonly TimeSpan _cooldown;
    private bool _running;
    private TimeSpan? _finishedAt;
    private readonly object _sync = new();

    public ChatClientLauncher(Func<string, string, Task> launch, Func<TimeSpan>? clock = null, TimeSpan? cooldown = null)
    {
        _launch = launch;
        _clock = clock ?? (() => Stopwatch.GetElapsedTime(0));
        _cooldown = cooldown ?? TimeSpan.FromMilliseconds(600);
    }

    public async Task<bool> TryOpenAsync(string bundleId, string name)
    {
        lock (_sync)
        {
            if (_running || _finishedAt is { } finished && _clock() - finished < _cooldown) return false;
            _running = true;
        }
        try { await _launch(bundleId, name); return true; }
        finally
        {
            lock (_sync) { _finishedAt = _clock(); _running = false; }
        }
    }
}
