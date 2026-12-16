using Laraue.Telegram.NET.Core.Services;
using Microsoft.EntityFrameworkCore;
using Update = Telegram.Bot.Types.Update;

namespace Laraue.Telegram.NET.UpdatesQueue.EFCore;

/// <summary>
/// Updates queue stored in the database. Chats are processed in parallel and the updates of one chat one by one,
/// but only within one application instance: several instances would take the same updates.
/// </summary>
public class EfCoreUpdatesQueue(
    IUpdatesQueueDbContext dbContext,
    BusyChats busyChats)
    : EfCoreUpdatesQueueBase(dbContext)
{
    public override async Task<IUpdateClaim?> ClaimNextAsync(CancellationToken cancellationToken = default)
    {
        var entity = await busyChats
            .ClaimAsync(
                busy => DbContext.Updates
                    .AsNoTracking()
                    .Where(u => !((IEnumerable<long>)busy).Contains(u.ChatId))
                    .OrderBy(u => u.Id)
                    .FirstOrDefaultAsync(cancellationToken),
                u => u.ChatId,
                cancellationToken)
            .ConfigureAwait(false);

        if (entity is null)
        {
            return null;
        }

        try
        {
            var update = Deserialize(entity.Body);

            return new Claim(this, update, entity.ChatId);
        }
        catch
        {
            busyChats.Release(entity.ChatId);
            throw;
        }
    }

    private sealed class Claim(EfCoreUpdatesQueue queue, Update update, long chatId) : IUpdateClaim
    {
        private bool _isReleased;

        public Update Update => update;

        public Task SetProcessedAsync(CancellationToken cancellationToken = default)
        {
            return queue.DeleteAsync(update, cancellationToken);
        }

        public Task SetFailedAsync(
            string error,
            string? stackTrace,
            CancellationToken cancellationToken = default)
        {
            return queue.MoveToFailedInTransactionAsync(update, error, stackTrace, cancellationToken);
        }

        public ValueTask DisposeAsync()
        {
            // A second dispose must not release the chat of a newer claim.
            if (!_isReleased)
            {
                _isReleased = true;
                queue.Release(chatId);
            }

            return ValueTask.CompletedTask;
        }
    }

    private void Release(long chatId)
    {
        busyChats.Release(chatId);
    }

    private async Task MoveToFailedInTransactionAsync(
        Update update,
        string error,
        string? stackTrace,
        CancellationToken cancellationToken)
    {
        await using var transaction = await DbContext.Database.BeginTransactionAsync(cancellationToken);
        await MoveToFailedAsync(update, error, stackTrace, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken);
    }
}
