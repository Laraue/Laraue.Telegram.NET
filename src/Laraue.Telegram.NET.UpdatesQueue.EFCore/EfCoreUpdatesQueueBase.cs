using System.Text.Json;
using Laraue.Telegram.NET.Core.Extensions;
using Laraue.Telegram.NET.Core.Services;
using Laraue.Telegram.NET.UpdatesQueue.EFCore.DataAccess;
using Microsoft.EntityFrameworkCore;
using Telegram.Bot;
using Update = Telegram.Bot.Types.Update;

namespace Laraue.Telegram.NET.UpdatesQueue.EFCore;

/// <summary>
/// The storage part of the updates queues over a <see cref="IUpdatesQueueDbContext"/>. Implementations define
/// how an update is claimed.
/// </summary>
public abstract class EfCoreUpdatesQueueBase(IUpdatesQueueDbContext dbContext) : IUpdatesQueue
{
    protected IUpdatesQueueDbContext DbContext => dbContext;

    public async Task AddAsync(IEnumerable<Update> updates, CancellationToken cancellationToken = default)
    {
        var updatesArray = updates.ToArray();
        if (updatesArray.Length > 0)
        {
            var allIds = updatesArray
                .Select(u => u.Id)
                .ToArray();

            var alreadyExistIds = await dbContext.Updates
                .Where(u => ((IEnumerable<int>)allIds).Contains(u.Id))
                .Select(x => x.Id)
                .ToArrayAsync(cancellationToken);
            
            var entities = updatesArray
                .ExceptBy(alreadyExistIds, u => u.Id)
                .Select(u => new DataAccess.Update
                {
                    Id = u.Id,
                    ChatId = u.GetQueueChatId(),
                    Body = JsonSerializer.Serialize(u, JsonBotAPI.Options),
                });
        
            dbContext.Updates.AddRange(entities);
            
            await dbContext
                .SaveChangesAsync(cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public abstract Task<IUpdateClaim?> ClaimNextAsync(CancellationToken cancellationToken = default);

    public Task<int> GetLastUpdateIdAsync(CancellationToken cancellationToken = default)
    {
        return dbContext.Updates
            .Select(u => u.Id)
            .DefaultIfEmpty()
            .MaxAsync(cancellationToken);
    }

    protected static Update Deserialize(string body)
    {
        return JsonSerializer.Deserialize<Update>(body, JsonBotAPI.Options)!;
    }

    /// <summary>
    /// Removes a processed update.
    /// </summary>
    protected Task DeleteAsync(Update update, CancellationToken cancellationToken)
    {
        return dbContext.Updates
            .Where(u => u.Id == update.Id)
            .ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>
    /// Moves an update to the failed ones. Has to be called within a transaction.
    /// </summary>
    protected async Task MoveToFailedAsync(
        Update update,
        string error,
        string? stackTrace,
        CancellationToken cancellationToken)
    {
        await DeleteAsync(update, cancellationToken).ConfigureAwait(false);

        var failedUpdate = new FailedUpdate
        {
            Id = update.Id,
            Body = JsonSerializer.Serialize(update, JsonBotAPI.Options),
            Error = error,
            StackTrace = stackTrace,
        };

        dbContext.FailedUpdates.Add(failedUpdate);

        await dbContext
            .SaveChangesAsync(cancellationToken)
            .ConfigureAwait(false);
    }
}
