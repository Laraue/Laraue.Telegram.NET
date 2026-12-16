using Laraue.Telegram.NET.Abstractions;
using Laraue.Telegram.NET.Core;
using Laraue.Telegram.NET.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Telegram.Bot;
using Telegram.Bot.Types;
using Xunit;

namespace Laraue.Telegram.NET.Tests.Polling;

/// <summary>
/// Updates of different chats are processed in parallel, of one chat one by one. A queue backed by a
/// DbContext must not be used by parallel operations, or Npgsql throws "Connection already open" (MIN-46).
/// </summary>
public class ProcessQueueUpdatesTests
{
    [Fact]
    public async Task ParallelUpdates_ShouldNotShareQueueInstance()
    {
        var router = await ProcessAsync(maxParallel: 10, Enumerable.Range(1, 10).Select(id => (id, (long)id)));

        Assert.Equal(10, router.Processed.Count);
        Assert.True(router.MaxRunning > 1);
    }

    [Fact]
    public async Task UpdatesOfOneChat_ShouldBeProcessedInOrder_WhenChatsRunInParallel()
    {
        var router = await ProcessAsync(maxParallel: 10, Enumerable.Range(1, 12).Select(id => (id, (long)(id % 3))));

        Assert.Equal(12, router.Processed.Count);
        Assert.Equal(3, router.MaxRunning);
        Assert.False(router.HasOverlapInChat);

        foreach (var chat in router.Processed.GroupBy(x => x.ChatId))
        {
            Assert.Equal(chat.Select(x => x.Id).Order(), chat.Select(x => x.Id));
        }
    }

    [Fact]
    public async Task ParallelUpdates_ShouldNotExceedMaxParallel()
    {
        var router = await ProcessAsync(maxParallel: 2, Enumerable.Range(1, 10).Select(id => (id, (long)id)));

        Assert.Equal(10, router.Processed.Count);
        Assert.Equal(2, router.MaxRunning);
    }

    private static async Task<RecordingRouter> ProcessAsync(
        int maxParallel,
        IEnumerable<(int Id, long ChatId)> updates)
    {
        var store = new InMemoryUpdatesQueue();
        await store.AddAsync(
            updates.Select(x => new Update { Id = x.Id, Message = new Message { Chat = new Chat { Id = x.ChatId } } }),
            TestContext.Current.CancellationToken);

        var router = new RecordingRouter();

        await using var provider = new ServiceCollection()
            .AddScoped<IUpdatesQueue>(_ => new SingleUserQueue(store))
            .AddSingleton<ITelegramRouter>(router)
            .AddSingleton(Mock.Of<ITelegramBotClient>())
            .AddSingleton(Options.Create(new TelegramNetOptions { Token = "test" }))
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .AddScoped<ITelegramUpdatesService, TelegramUpdatesService>()
            .BuildServiceProvider();

        await using var scope = provider.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ITelegramUpdatesService>();

        await service.ProcessQueueUpdatesAsync(maxParallel, TestContext.Current.CancellationToken);

        Assert.Null(await store.ClaimNextAsync(TestContext.Current.CancellationToken));

        return router;
    }

    /// <summary>
    /// Behaves like a queue over a DbContext: one instance can't be used for two claims at once.
    /// </summary>
    private sealed class SingleUserQueue(InMemoryUpdatesQueue store) : IUpdatesQueue
    {
        private int _claims;

        public Task AddAsync(IEnumerable<Update> updates, CancellationToken cancellationToken = default)
            => store.AddAsync(updates, cancellationToken);

        public Task<IUpdateClaim?> ClaimNextAsync(CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _claims) > 1)
            {
                throw new InvalidOperationException("Connection already open");
            }

            return store.ClaimNextAsync(cancellationToken);
        }

        public Task<int> GetLastUpdateIdAsync(CancellationToken cancellationToken = default)
            => store.GetLastUpdateIdAsync(cancellationToken);
    }

    private sealed class RecordingRouter : ITelegramRouter
    {
        private readonly Lock _lock = new();
        private readonly List<long> _running = [];

        public List<(int Id, long ChatId)> Processed { get; } = [];
        public int MaxRunning { get; private set; }
        public bool HasOverlapInChat { get; private set; }

        public async Task RouteAsync(Update update, CancellationToken cancellationToken = default)
        {
            var chatId = update.Message!.Chat.Id;
            lock (_lock)
            {
                HasOverlapInChat |= _running.Contains(chatId);
                _running.Add(chatId);
                MaxRunning = Math.Max(MaxRunning, _running.Count);
            }

            await Task.Delay(50, cancellationToken);

            lock (_lock)
            {
                _running.Remove(chatId);
                Processed.Add((update.Id, chatId));
            }
        }
    }
}
