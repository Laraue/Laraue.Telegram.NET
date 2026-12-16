using Laraue.Telegram.NET.Abstractions;
using Laraue.Telegram.NET.Core;
using Laraue.Telegram.NET.Core.Services;
using Laraue.Telegram.NET.UpdatesQueue.EFCore;
using Laraue.Telegram.NET.UpdatesQueue.EFCore.DataAccess;
using Laraue.Telegram.NET.UpdatesQueue.EFCore.PostgreSql;
using Laraue.Telegram.NET.UpdatesQueue.EFCore.PostgreSql.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Telegram.Bot;
using Telegram.Bot.Types;
using Testcontainers.PostgreSql;
using Xunit;
using QueuedUpdate = Laraue.Telegram.NET.UpdatesQueue.EFCore.DataAccess.Update;
using Update = Telegram.Bot.Types.Update;

namespace Laraue.Telegram.NET.Tests.UpdatesQueue;

/// <summary>
/// One PostgreSQL container for the tests of the class. Requires Docker.
/// </summary>
public sealed class PostgreSqlFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18-alpine").WithDatabase("queue_tests").Build();

    public string ConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}

public class EfCorePostgreSqlUpdatesQueueTests
    : UpdatesQueueContractTests, IClassFixture<PostgreSqlFixture>, IDisposable
{
    private readonly PostgreSqlFixture _fixture;
    private readonly List<PostgreSqlDbContext> _contexts = [];

    public EfCorePostgreSqlUpdatesQueueTests(PostgreSqlFixture fixture)
    {
        _fixture = fixture;

        var context = GetDbContext();
        context.Database.EnsureDeleted();
        context.Database.EnsureCreated();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    // A new context is a new connection, as in another application instance.
    protected override IUpdatesQueue CreateQueue() => new EfCorePostgreSqlUpdatesQueue(GetDbContext());

    [Fact]
    public async Task SetFailed_ShouldStoreFailedUpdate_Always()
    {
        await CreateQueue().AddAsync([Message(1, chatId: 10)], Token);

        await using (var claim = await CreateQueue().ClaimNextAsync(Token))
        {
            await claim!.SetFailedAsync("Boom", "Trace", Token);
        }

        var failed = Assert.Single(GetDbContext().FailedUpdates);
        Assert.Equal("Boom", failed.Error);
        Assert.Empty(GetDbContext().Updates);
    }

    [Fact]
    public async Task TwoInstances_ShouldProcessEachUpdateOnce_AndKeepOrderInChat()
    {
        await CreateQueue().AddAsync(Enumerable.Range(1, 40).Select(id => Message(id, chatId: id % 5)), Token);

        var router = new RecordingRouter();
        await using var first = BuildInstance(router);
        await using var second = BuildInstance(router);

        // A claim query can find nothing right when another instance completes an update, so repeat until empty.
        for (var i = 0; i < 10 && router.Processed.Count < 40; i++)
        {
            await Task.WhenAll(ProcessAsync(first), ProcessAsync(second));
        }

        Assert.Equal(Enumerable.Range(1, 40), router.Processed.Select(x => x.Id).Order());
        Assert.False(router.HasOverlapInChat);

        foreach (var chat in router.Processed.GroupBy(x => x.ChatId))
        {
            Assert.Equal(chat.Select(x => x.Id).Order(), chat.Select(x => x.Id));
        }

        Assert.Empty(GetDbContext().Updates);
    }

    private ServiceProvider BuildInstance(ITelegramRouter router)
    {
        return new ServiceCollection()
            .AddEfCorePostgreSqlUpdatesQueue<PostgreSqlDbContext>()
            .AddSingleton(new DbContextOptionsBuilder<PostgreSqlDbContext>()
                .UseNpgsql(_fixture.ConnectionString)
                .Options)
            .AddSingleton(router)
            .AddSingleton(Mock.Of<ITelegramBotClient>())
            .AddSingleton(Options.Create(new TelegramNetOptions { Token = "test" }))
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .AddScoped<ITelegramUpdatesService, TelegramUpdatesService>()
            .BuildServiceProvider();
    }

    private static async Task ProcessAsync(IServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();

        await scope.ServiceProvider
            .GetRequiredService<ITelegramUpdatesService>()
            .ProcessQueueUpdatesAsync(4, Token);
    }

    private PostgreSqlDbContext GetDbContext()
    {
        var context = new PostgreSqlDbContext(new DbContextOptionsBuilder<PostgreSqlDbContext>()
            .UseNpgsql(_fixture.ConnectionString)
            .Options);

        lock (_contexts)
        {
            _contexts.Add(context);
        }

        return context;
    }

    // Also ends the transactions of the claims a failed test has left.
    public void Dispose()
    {
        foreach (var context in _contexts)
        {
            context.Dispose();
        }
    }

    private sealed class RecordingRouter : ITelegramRouter
    {
        private readonly Lock _lock = new();
        private readonly List<long> _running = [];

        public List<(int Id, long ChatId)> Processed { get; } = [];
        public bool HasOverlapInChat { get; private set; }

        public async Task RouteAsync(Update update, CancellationToken cancellationToken = default)
        {
            var chatId = update.Message!.Chat.Id;
            lock (_lock)
            {
                HasOverlapInChat |= _running.Contains(chatId);
                _running.Add(chatId);
            }

            await Task.Delay(5, cancellationToken);

            lock (_lock)
            {
                _running.Remove(chatId);
                Processed.Add((update.Id, chatId));
            }
        }
    }
}

/// <summary>
/// Names the queue table and its columns differently from the entity, as applications do.
/// </summary>
public class PostgreSqlDbContext(DbContextOptions<PostgreSqlDbContext> options)
    : DbContext(options), IUpdatesQueueDbContext
{
    public DbSet<QueuedUpdate> Updates { get; set; }

    public DbSet<FailedUpdate> FailedUpdates { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<QueuedUpdate>(builder =>
        {
            builder.ToTable("queued_updates", "telegram");
            builder.Property(x => x.Id).HasColumnName("update_id");
            builder.Property(x => x.ChatId).HasColumnName("chat_id");
            builder.Property(x => x.Body).HasColumnName("body");
        });
    }
}
