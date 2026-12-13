namespace SlideCAD.Documents;

// One active reader. Closing the only open menu cancels its wait before a new menu opens.
public sealed class ReadGate
{
    public static bool Supported(string path) =>
        Path.IsPathFullyQualified(path) && (path.StartsWith(@"\\") || path[1] == ':');

    public static async Task<T> WithDeadline<T>(Func<CancellationToken, Task<T>> read,
        CancellationToken token, int milliseconds = 10000)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(milliseconds);
        return await read(deadline.Token).WaitAsync(deadline.Token);
    }

    readonly SemaphoreSlim gate = new(1, 1);

    public async Task<T> Run<T>(Func<Task<T>> read, CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            token.ThrowIfCancellationRequested();
            return await read();
        }
        finally { gate.Release(); }
    }
}
