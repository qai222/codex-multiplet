namespace CodexMultiplet;

// A blocked accessibility provider must neither stall the form nor accumulate
// more work. Calls enter here from the UI thread and use COM only on the worker.
internal sealed class TerminalWorker : IDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private Task? current;

    public Task<T> Run<T>(Func<TerminalWindows, T> action) => Run((windows, _) => action(windows));

    public async Task<T> Run<T>(Func<TerminalWindows, CancellationToken, T> action)
    {
        if (current is { IsCompleted: false })
            throw new TimeoutException();

        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token = request.Token;
        var task = Task.Run(() => action(new TerminalWindows(new WindowsDesktop()), token), token);
        current = task;
        try
        {
            return await task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        finally
        {
            // A read that returns after timeout may no longer issue a selection.
            request.Cancel();
        }
    }

    public void Dispose()
    {
        if (!lifetime.IsCancellationRequested)
            lifetime.Cancel();
        lifetime.Dispose();
    }
}
