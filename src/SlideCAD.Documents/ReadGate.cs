namespace SlideCAD.Documents;

// One active reader. Closing the only open menu cancels its wait before a new menu opens.
public sealed class ReadGate
{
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
