using Laraue.Telegram.NET.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;

namespace Laraue.Telegram.NET.Core.Services;

public interface ITelegramUpdatesService
{
    /// <summary>
    /// Load all new updates to the application <see cref="IUpdatesQueue"/>.
    /// Returns latest update offset.
    /// </summary>
    /// <param name="offset">The first update id to load.</param>
    /// <param name="limit">Max updates to load per request.</param>
    /// <param name="timeout">Seconds Telegram waits for new updates when there are none, 0 for short polling.</param>
    /// <param name="cancellationToken"></param>
    Task<int> LoadNewUpdatesToQueueAsync(
        int offset,
        int limit,
        int timeout = 0,
        CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Process all queue updates.
    /// </summary>
    /// <param name="maxParallel">How many chats to process at once.</param>
    /// <param name="cancellationToken"></param>
    /// <returns></returns>
    Task ProcessQueueUpdatesAsync(
        int maxParallel,
        CancellationToken cancellationToken = default);
}

public class TelegramUpdatesService(
    ITelegramBotClient telegramBotClient,
    IUpdatesQueue updatesQueue,
    IServiceProvider serviceProvider,
    ILogger<TelegramUpdatesService> logger,
    IEnumerable<IExceptionHandler> exceptionHandlers,
    IOptions<TelegramNetOptions> options)
    : ITelegramUpdatesService
{
    /// <summary>
    /// How long a getUpdates request may take beyond the long polling timeout before it is abandoned.
    /// Without it a hung connection is noticed only after HttpClient's default 100 seconds (BRD-384).
    /// </summary>
    private readonly TimeSpan _getUpdatesGrace = TimeSpan.FromMilliseconds(options.Value.LongPoolingTimeoutGrace);

    public async Task<int> LoadNewUpdatesToQueueAsync(
        int offset,
        int limit,
        int timeout,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var updates = await GetUpdatesAsync(offset, limit, timeout, cancellationToken)
                .ConfigureAwait(false);

            if (updates.Length > 0)
            {
                await updatesQueue.AddAsync(updates, cancellationToken).ConfigureAwait(false);
            
                offset = updates.Last().Id + 1;
            }
            
            if (updates.Length < limit)
            {
                return offset;
            }
        }

        return offset;
    }

    /// <summary>
    /// Requests updates with a deadline of the long polling timeout plus <see cref="_getUpdatesGrace"/>:
    /// Telegram answers within the timeout, so a request that takes longer hangs. Only getUpdates gets the
    /// deadline, other requests such as file uploads keep the client's own timeout.
    /// </summary>
    private async Task<Update[]> GetUpdatesAsync(
        int offset,
        int limit,
        int timeout,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(timeout) + _getUpdatesGrace);

        try
        {
            return await telegramBotClient
                .GetUpdates(offset, limit, timeout, cancellationToken: deadline.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException e) when (!cancellationToken.IsCancellationRequested)
        {
            // The same exception Telegram.Bot throws when HttpClient times out, so it counts as an outage.
            throw new RequestException("Request timed out", e);
        }
    }

    public async Task ProcessQueueUpdatesAsync(
        int maxParallel,
        CancellationToken cancellationToken)
    {
        var tasks = Enumerable
            .Range(0, maxParallel)
            .Select(_ => ProcessClaimsAsync(cancellationToken));

        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    /// <summary>
    /// Processes updates one by one while the queue has one to claim.
    /// </summary>
    private async Task ProcessClaimsAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            // Claims are processed in parallel, so each one has its own scope. The queue may hold a DbContext,
            // which must not be shared between parallel operations.
            await using var queueScope = serviceProvider.CreateAsyncScope();
            var queue = queueScope.ServiceProvider.GetRequiredService<IUpdatesQueue>();

            await using var claim = await queue
                .ClaimNextAsync(cancellationToken)
                .ConfigureAwait(false);

            if (claim is null)
            {
                return;
            }

            await ProcessUpdateAsync(claim, cancellationToken).ConfigureAwait(false);
        }
    }
    
    private async Task ProcessUpdateAsync(
        IUpdateClaim claim,
        CancellationToken cancellationToken)
    {
        var update = claim.Update;
        
        Exception? error = null;

        await using (var routeScope = serviceProvider.CreateAsyncScope())
        {
            var telegramRouter = routeScope.ServiceProvider.GetRequiredService<ITelegramRouter>();

            try
            {
                await telegramRouter
                    .RouteAsync(update, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception e)
            {
                error = e;

                foreach (var handler in exceptionHandlers)
                {
                    if (await handler.TryHandleAsync(e, cancellationToken))
                    {
                        error = null;
                        break;
                    }
                }
            }
        }

        // The router's scope is not reused by the queue, so changes a failed handler left in its DbContext
        // are not saved together with the failed update.
        if (error is null)
        {
            await claim
                .SetProcessedAsync(cancellationToken)
                .ConfigureAwait(false);

            logger.LogDebug("Processed update {Id}", update.Id);

            return;
        }

        await claim
            .SetFailedAsync(
                error.Message,
                error.StackTrace,
                cancellationToken)
            .ConfigureAwait(false);

        logger.LogError(error, "Error while handling update {Id}, {Message}", update.Id, error.Message);
    }
}