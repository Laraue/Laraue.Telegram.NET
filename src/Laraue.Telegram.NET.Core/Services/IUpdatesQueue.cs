using Telegram.Bot.Types;

namespace Laraue.Telegram.NET.Core.Services;

public interface IUpdatesQueue
{
    /// <summary>
    /// Store updates to the queue.
    /// </summary>
    Task AddAsync(
        IEnumerable<Update> updates,
        CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Takes the oldest update of a chat nobody else is processing, or returns null when there is none. Until
    /// the claim has a result or is disposed, no other claim gets an update of the same chat, see
    /// <see cref="Extensions.UpdateExtensions.GetQueueChatId"/>. A queue instance holds one claim at a time:
    /// to process chats in parallel, take each claim from a queue of its own scope.
    /// </summary>
    Task<IUpdateClaim?> ClaimNextAsync(CancellationToken cancellationToken = default);
    
    Task<int> GetLastUpdateIdAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// An update taken from the queue. Disposing it without setting a result returns the update to the queue.
/// </summary>
public interface IUpdateClaim : IAsyncDisposable
{
    Update Update { get; }

    /// <summary>
    /// Set the update state as successfully processed.
    /// </summary>
    Task SetProcessedAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Set the update state as failed.
    /// </summary>
    Task SetFailedAsync(
        string error,
        string? stackTrace,
        CancellationToken cancellationToken = default);
}
