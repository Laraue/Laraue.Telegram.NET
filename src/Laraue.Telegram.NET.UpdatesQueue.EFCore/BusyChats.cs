namespace Laraue.Telegram.NET.UpdatesQueue.EFCore;

/// <summary>
/// The chats whose updates are being processed by this application instance. Shared by all
/// <see cref="EfCoreUpdatesQueue"/> instances, so it has to be a singleton.
/// </summary>
public sealed class BusyChats
{
    private readonly SemaphoreSlim _claiming = new(1, 1);
    private readonly HashSet<long> _chats = [];
    private readonly Lock _lock = new();

    /// <summary>
    /// Looks for an item of a chat that is not busy and marks the chat as busy.
    /// </summary>
    /// <param name="findAsync">Finds the item, skipping the passed busy chats.</param>
    /// <param name="getChatId">The chat of the found item.</param>
    /// <param name="cancellationToken"></param>
    public async Task<T?> ClaimAsync<T>(
        Func<List<long>, Task<T?>> findAsync,
        Func<T, long> getChatId,
        CancellationToken cancellationToken = default)
        where T : class
    {
        // One claim at a time, otherwise two of them could take the same chat. A release does not wait: the
        // busy chats are read before the search, and a chat released by then has no processed updates left.
        await _claiming.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            List<long> busyChats;
            lock (_lock)
            {
                busyChats = _chats.ToList();
            }

            var item = await findAsync(busyChats).ConfigureAwait(false);
            if (item is null)
            {
                return null;
            }

            lock (_lock)
            {
                _chats.Add(getChatId(item));
            }

            return item;
        }
        finally
        {
            _claiming.Release();
        }
    }

    /// <summary>
    /// Allows to claim the chat again.
    /// </summary>
    public void Release(long chatId)
    {
        lock (_lock)
        {
            _chats.Remove(chatId);
        }
    }
}
