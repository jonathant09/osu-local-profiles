namespace OsuLocalProfiles.Http;

/// <summary>Cancellation for operations explicitly started from the page.</summary>
internal sealed class ManualOperations
{
    private readonly Dictionary<string, CancellationTokenSource> running = new();

    public CancellationTokenSource? Start(string operation, string? unless = null)
    {
        lock (running)
        {
            if (running.ContainsKey(operation) || unless is not null && running.ContainsKey(unless)) return null;
            var source = new CancellationTokenSource();
            running.Add(operation, source);
            return source;
        }
    }

    public bool Active(string operation)
    {
        lock (running) return running.ContainsKey(operation);
    }

    public bool Cancel(string operation)
    {
        lock (running)
        {
            if (!running.TryGetValue(operation, out var source)) return false;
            source.Cancel();
            return true;
        }
    }

    public void Finish(string operation)
    {
        lock (running)
        {
            if (running.Remove(operation, out var source)) source.Dispose();
        }
    }
}
