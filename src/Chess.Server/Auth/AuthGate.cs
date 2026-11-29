namespace Chess.Server.Auth;

/// <summary>
/// Lets one login operation use the database at a time. Without it, requests sent together could
/// get past the attempt limit, use a code twice or claim the same username. This is enough for
/// a single server.
/// </summary>
public sealed class AuthGate
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    public async Task<T> RunAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken)
    {
        await _semaphore.WaitAsync(cancellationToken);
        try
        {
            return await operation();
        }
        finally
        {
            _semaphore.Release();
        }
    }
}
