namespace OfflineAvMirror.Core.State;

public sealed record TelemetrySnapshot(
    double BytesPerSecond,
    long NetworkBytes,
    long CachedBytes,
    TimeSpan ActiveElapsed,
    TimeSpan? EstimatedRemaining);

/// <summary>
/// Smooth rolling-window transfer telemetry (speed, elapsed active time, ETA)
/// that pauses cleanly without skewing speed averages.
/// </summary>
public sealed class TransferTelemetry
{
    private const long WindowMs = 3000;
    private readonly Lock _gate = new();
    private readonly Queue<(long ActiveMs, long NetBytes)> _samples = new();
    private readonly Func<long> _clockMs;

    private long _lastTickMs;
    private long _activeElapsedMs;
    private bool _paused;

    public TransferTelemetry(Func<long>? clockMs = null)
    {
        _clockMs = clockMs ?? (() => Environment.TickCount64);
        _lastTickMs = _clockMs();
        _samples.Enqueue((0, 0));
    }

    public void SetPaused(bool paused)
    {
        lock (_gate)
        {
            var now = _clockMs();
            if (!_paused)
                _activeElapsedMs += Math.Max(0, now - _lastTickMs);
            _lastTickMs = now;

            if (_paused && !paused)
            {
                // Resuming: reset rolling window baseline so pause gap doesn't depress speed.
                var lastBytes = _samples.Count > 0 ? _samples.Last().NetBytes : 0;
                _samples.Clear();
                _samples.Enqueue((_activeElapsedMs, lastBytes));
            }

            _paused = paused;
        }
    }

    public TelemetrySnapshot Sample(
        long networkBytes,
        long cachedBytes,
        double completedFraction)
    {
        lock (_gate)
        {
            var now = _clockMs();
            if (!_paused)
                _activeElapsedMs += Math.Max(0, now - _lastTickMs);
            _lastTickMs = now;

            if (!_paused)
            {
                _samples.Enqueue((_activeElapsedMs, networkBytes));
                while (_samples.Count > 2 && _activeElapsedMs - _samples.Peek().ActiveMs > WindowMs)
                    _samples.Dequeue();
            }

            double bps = 0;
            if (!_paused && _samples.Count >= 2)
            {
                var oldest = _samples.Peek();
                var dtMs = _activeElapsedMs - oldest.ActiveMs;
                var dBytes = networkBytes - oldest.NetBytes;
                if (dtMs >= 150 && dBytes > 0)
                    bps = dBytes * 1000.0 / dtMs;
            }

            if (!_paused && bps <= 0 && _activeElapsedMs >= 500 && networkBytes > 0)
                bps = networkBytes * 1000.0 / _activeElapsedMs;

            TimeSpan? eta = null;
            if (!_paused && completedFraction is > 0.01 and < 1.0 && _activeElapsedMs >= 1000)
            {
                var remainingMs = _activeElapsedMs * (1.0 - completedFraction) / completedFraction;
                if (remainingMs is > 0 and < 86_400_000)
                    eta = TimeSpan.FromMilliseconds(remainingMs);
            }

            return new TelemetrySnapshot(
                BytesPerSecond: bps,
                NetworkBytes: networkBytes,
                CachedBytes: cachedBytes,
                ActiveElapsed: TimeSpan.FromMilliseconds(_activeElapsedMs),
                EstimatedRemaining: eta);
        }
    }
}
