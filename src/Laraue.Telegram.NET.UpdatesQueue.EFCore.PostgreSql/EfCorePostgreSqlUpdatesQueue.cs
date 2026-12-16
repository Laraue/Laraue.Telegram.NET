using System.Data;
using System.Runtime.CompilerServices;
using Laraue.Telegram.NET.Core.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Telegram.Bot.Types;
using QueuedUpdate = Laraue.Telegram.NET.UpdatesQueue.EFCore.DataAccess.Update;

namespace Laraue.Telegram.NET.UpdatesQueue.EFCore.PostgreSql;

/// <summary>
/// Updates queue in PostgreSQL that several application instances can process. A claim is a row lock held by
/// an open transaction until the update has a result, so it is released also when the process dies.
/// </summary>
public class EfCorePostgreSqlUpdatesQueue(IUpdatesQueueDbContext dbContext)
    : EfCoreUpdatesQueueBase(dbContext)
{
    // Queues are created per claim, the SQL depends only on the application's model.
    private static readonly ConditionalWeakTable<IModel, string> ClaimSqlByModel = new();

    public override async Task<IUpdateClaim?> ClaimNextAsync(CancellationToken cancellationToken = default)
    {
        // Read committed: a row deleted by another claim after the query has started is skipped, not taken.
        var transaction = await DbContext.Database
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            // Not composed with other operators, otherwise EF Core would wrap the locking query in a subquery.
            var entities = await DbContext.Updates
                .FromSqlRaw(GetClaimSql())
                .AsNoTracking()
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (entities is [var entity])
            {
                return new Claim(this, transaction, Deserialize(entity.Body));
            }
        }
        catch
        {
            await transaction.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        await transaction.DisposeAsync().ConfigureAwait(false);

        return null;
    }

    private string GetClaimSql()
    {
        var entityType = DbContext.Updates.EntityType;

        return ClaimSqlByModel.GetValue(
            entityType.Model,
            _ => BuildClaimSql(entityType, DbContext.Database.GetService<ISqlGenerationHelper>()));
    }

    /// <summary>
    /// Locks the oldest update among the first ones of each chat. While it is locked, the next updates of its
    /// chat are not first, so the other claims skip the whole chat.
    /// </summary>
    private static string BuildClaimSql(IEntityType entityType, ISqlGenerationHelper sql)
    {
        // The application names the table and the columns, take them from its model.
        var table = StoreObjectIdentifier.Create(entityType, StoreObjectType.Table)!.Value;

        var tableName = sql.DelimitIdentifier(table.Name, table.Schema);
        var id = Column(nameof(QueuedUpdate.Id));
        var chatId = Column(nameof(QueuedUpdate.ChatId));

        return $"""
            SELECT u.* FROM {tableName} AS u
            WHERE NOT EXISTS (
                SELECT 1 FROM {tableName} AS p WHERE p.{chatId} = u.{chatId} AND p.{id} < u.{id})
            ORDER BY u.{id}
            LIMIT 1
            FOR UPDATE SKIP LOCKED
            """;

        string Column(string property)
        {
            return sql.DelimitIdentifier(entityType.FindProperty(property)!.GetColumnName(table)!);
        }
    }

    private sealed class Claim(
        EfCorePostgreSqlUpdatesQueue queue,
        IDbContextTransaction transaction,
        Update update)
        : IUpdateClaim
    {
        public Update Update => update;

        public async Task SetProcessedAsync(CancellationToken cancellationToken = default)
        {
            await queue.DeleteAsync(update, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        public async Task SetFailedAsync(
            string error,
            string? stackTrace,
            CancellationToken cancellationToken = default)
        {
            await queue.MoveToFailedAsync(update, error, stackTrace, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        public ValueTask DisposeAsync()
        {
            // Rolls back and so unlocks the update when no result was set.
            return transaction.DisposeAsync();
        }
    }
}
