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
using Telegram.Bot.Types.Enums;
using Xunit;

namespace Laraue.Telegram.NET.Tests.Polling;

public class TelegramQueueBackgroundServiceTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SlowChat_ShouldNotDelayOtherChats_AndKeepItsOwnOrder()
    {
        var queue = new InMemoryUpdatesQueue();
        var router = new BlockingRouter(blockedUpdateId: 1);
        await using var provider = BuildProvider(queue, router, maxParallel: 2);
        var worker = ActivatorUtilities.CreateInstance<TelegramQueueBackgroundService>(provider);

        await queue.AddAsync([Message(1, chatId: 10), Message(2, chatId: 10)], Token);
        await worker.StartAsync(Token);
        await router.Blocked.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);

        // Added while the first update is still being handled.
        await queue.AddAsync([Message(3, chatId: 20)], Token);
        await router.WaitForProcessedAsync(1);
        Assert.Equal([3], router.Processed);

        router.Unblock.SetResult();
        await router.WaitForProcessedAsync(3);
        Assert.Equal([3, 1, 2], router.Processed);

        await worker.StopAsync(Token);
    }

    [Fact]
    public async Task Start_ShouldFail_WhenMaxParallelIsNotPositive()
    {
        await using var provider = BuildProvider(new InMemoryUpdatesQueue(), new BlockingRouter(0), maxParallel: 0);
        var worker = ActivatorUtilities.CreateInstance<TelegramQueueBackgroundService>(provider);

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await worker.StartAsync(Token);
            await worker.ExecuteTask!;
        });
    }

    private static ServiceProvider BuildProvider(IUpdatesQueue queue, ITelegramRouter router, int maxParallel)
    {
        return new ServiceCollection()
            .AddSingleton(queue)
            .AddSingleton(router)
            .AddSingleton(Mock.Of<ITelegramBotClient>())
            .AddSingleton(Options.Create(new TelegramNetOptions
            {
                Token = "test",
                TelegramUpdatesMaxParallel = maxParallel,
                TelegramUpdatesPoolInterval = 10,
            }))
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .AddScoped<ITelegramUpdatesService, TelegramUpdatesService>()
            .BuildServiceProvider();
    }

    private static Update Message(int id, long chatId) => new()
    {
        Id = id,
        Message = new Message { Chat = new Chat { Id = chatId, Type = ChatType.Private } },
    };

    private sealed class BlockingRouter(int blockedUpdateId) : ITelegramRouter
    {
        private readonly Lock _lock = new();
        private readonly List<int> _processed = [];

        public TaskCompletionSource Blocked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Unblock { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int[] Processed
        {
            get
            {
                lock (_lock)
                {
                    return _processed.ToArray();
                }
            }
        }

        public async Task RouteAsync(Update update, CancellationToken cancellationToken = default)
        {
            if (update.Id == blockedUpdateId)
            {
                Blocked.SetResult();
                await Unblock.Task.WaitAsync(cancellationToken);
            }

            lock (_lock)
            {
                _processed.Add(update.Id);
            }
        }

        public async Task WaitForProcessedAsync(int count)
        {
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (Processed.Length < count)
            {
                Assert.True(DateTime.UtcNow < deadline, $"Only {Processed.Length} updates were processed");
                await Task.Delay(10, Token);
            }
        }
    }
}
