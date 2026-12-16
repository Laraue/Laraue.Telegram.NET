using Laraue.Telegram.NET.Core.Extensions;
using Telegram.Bot.Types;

namespace Laraue.Telegram.NET.Core.Services;

/// <summary>
/// Updates queue kept in the process memory, without a database. Meant for tests and local runs: updates not yet
/// processed are lost when the application stops, and failed ones are dropped.
/// <para>
/// Chats are processed in parallel and the updates of one chat one by one. A claimed update stays in the list
/// until it gets a result, and its chat is busy until the claim is disposed. It works within one application
/// instance only, and has to be registered as a singleton.
/// </para>
/// </summary>
public class InMemoryUpdatesQueue : IUpdatesQueue
{
    private readonly List<Update> _updates = [];
    private readonly HashSet<long> _busyChats = [];
    private readonly Lock _lock = new();
    
    public Task AddAsync(IEnumerable<Update> updates, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _updates.AddRange(updates);
        }
        
        return Task.CompletedTask;
    }

    public Task<IUpdateClaim?> ClaimNextAsync(CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            var update = _updates
                .Where(u => !_busyChats.Contains(u.GetQueueChatId()))
                .MinBy(u => u.Id);

            if (update is null)
            {
                return Task.FromResult<IUpdateClaim?>(null);
            }

            _busyChats.Add(update.GetQueueChatId());

            return Task.FromResult<IUpdateClaim?>(new Claim(this, update));
        }
    }

    public Task<int> GetLastUpdateIdAsync(CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            return Task.FromResult(_updates.Select(u => u.Id).DefaultIfEmpty().Max());
        }
    }

    private void Remove(Update update)
    {
        lock (_lock)
        {
            _updates.Remove(update);
        }
    }

    private void Release(long chatId)
    {
        lock (_lock)
        {
            _busyChats.Remove(chatId);
        }
    }

    private sealed class Claim(InMemoryUpdatesQueue queue, Update update) : IUpdateClaim
    {
        private bool _isReleased;

        public Update Update => update;

        public Task SetProcessedAsync(CancellationToken cancellationToken = default)
        {
            queue.Remove(update);

            return Task.CompletedTask;
        }

        public Task SetFailedAsync(
            string error,
            string? stackTrace,
            CancellationToken cancellationToken = default)
        {
            return SetProcessedAsync(cancellationToken);
        }

        public ValueTask DisposeAsync()
        {
            // A second dispose must not release the chat of a newer claim.
            if (!_isReleased)
            {
                _isReleased = true;
                queue.Release(update.GetQueueChatId());
            }

            return ValueTask.CompletedTask;
        }
    }
}
