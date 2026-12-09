namespace OfflineAvMirror.Core.State;

/// <summary>
/// Cooperative pause gate shared across parallel download workers.
/// Cancellation always breaks through a pause immediately.
/// </summary>
public sealed class PauseController
{
    private readonly Lock _gate = new();
    private TaskCompletionSource? _resumeSignal;

    public bool IsPaused
    {
        get
        {
            lock (_gate)
                return _resumeSignal is not null;
        }
    }

    public event Action<bool>? StateChanged;

    public void Pause()
    {
        var changed = false;
        lock (_gate)
        {
            if (_resumeSignal is null)
            {
                _resumeSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                changed = true;
            }
        }

        if (changed)
            StateChanged?.Invoke(true);
    }

    public void Resume()
    {
        TaskCompletionSource? signal = null;
        lock (_gate)
        {
            if (_resumeSignal is not null)
            {
                signal = _resumeSignal;
                _resumeSignal = null;
            }
        }

        if (signal is not null)
        {
            signal.TrySetResult();
            StateChanged?.Invoke(false);
        }
    }

    public Task WaitIfPausedAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        Task? waitTask;
        lock (_gate)
            waitTask = _resumeSignal?.Task;

        return waitTask is null ? Task.CompletedTask : waitTask.WaitAsync(ct);
    }
}
