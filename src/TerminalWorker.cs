using System.Collections.Concurrent;

namespace CodexMultiplet;

// Accessibility calls into a different process can stall. Keep the form
// responsive and never queue more selection requests behind a stalled call.
internal sealed class TerminalWorker : IDisposable
{
    private readonly BlockingCollection<Action> work = new();
    private TerminalWindows? terminals;
    private Task? current;
    private readonly CancellationTokenSource lifetime = new();

    public TerminalWorker()
    {
        var thread = new Thread(() =>
        {
            foreach (var action in work.GetConsumingEnumerable())
                action();
            work.Dispose();
        }) { IsBackground = true, Name = "Terminal accessibility" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    public Task<T> Run<T>(Func<TerminalWindows, T> action) => Run((windows, _) => action(windows));

    public async Task<T> Run<T>(Func<TerminalWindows, CancellationToken, T> action)
    {
        if (current is { IsCompleted: false })
            throw new TimeoutException();

        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token = request.Token;
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        current = completion.Task;
        work.Add(() =>
        {
            try { completion.SetResult(action(terminals ??= new TerminalWindows(new WindowsDesktop()), token)); }
            catch (Exception error) { completion.SetException(error); }
        });
        try
        {
            return await completion.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        finally
        {
            // A blocked provider cannot be interrupted, but a read that returns
            // after timeout must no longer be allowed to issue a selection.
            request.Cancel();
        }
    }

    private bool disposed;
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        lifetime.Cancel();
        lifetime.Dispose();
        work.CompleteAdding();
    }
}
