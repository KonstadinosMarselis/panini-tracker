namespace PaniniTracker.Web.Services;

// Serialize the mutation together with snapshot verification and rollback.
public sealed class CollectionEditQueue
{
    private readonly SemaphoreSlim gate = new(1, 1);

    public async Task RunAsync(Func<Task> edit)
    {
        await gate.WaitAsync();
        try { await edit(); }
        finally { gate.Release(); }
    }
}
