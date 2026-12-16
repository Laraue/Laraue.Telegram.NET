using Laraue.Telegram.NET.Core.Services;
using Laraue.Telegram.NET.UpdatesQueue.EFCore;
using Microsoft.EntityFrameworkCore;
using Telegram.Bot.Types;
using Xunit;

namespace Laraue.Telegram.NET.Tests.UpdatesQueue;

[Collection("DatabaseTests")]
public class EfCoreUpdatesQueueTests : UpdatesQueueContractTests
{
    private readonly BusyChats _busyChats = new();

    public EfCoreUpdatesQueueTests()
    {
        var context = GetDbContext();

        context.Database.EnsureDeleted();
        context.Database.EnsureCreated();
    }

    protected override IUpdatesQueue CreateQueue() => GetService();

    [Fact]
    public async Task Add_ShouldStoreChatId_Always()
    {
        await GetService().AddAsync([Message(1, chatId: -100)], TestContext.Current.CancellationToken);

        var stored = Assert.Single(GetDbContext().Updates);
        Assert.Equal(-100, stored.ChatId);
    }

    [Fact]
    public async Task SetFailed_ShouldStoreFailedUpdate_Always()
    {
        await GetService().AddAsync([Message(1, chatId: 10)], TestContext.Current.CancellationToken);

        await using var claim = await GetService().ClaimNextAsync(TestContext.Current.CancellationToken);
        await claim!.SetFailedAsync("Boom", "Trace", TestContext.Current.CancellationToken);

        var failed = Assert.Single(GetDbContext().FailedUpdates);
        Assert.Equal("Boom", failed.Error);
        Assert.Empty(GetDbContext().Updates);
    }
    
    [Fact]
    public async Task GetLastUpdateId_ShouldReturnHighestUpdateId_Always()
    {
        var updatesQueue = GetService();
        
        var updateId = await updatesQueue.GetLastUpdateIdAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, updateId);
        
        await updatesQueue.AddAsync(
            [new Update { Id = 1, }],
            TestContext.Current.CancellationToken);
        
        await updatesQueue.AddAsync(
            [new Update { Id = 2, }],
            TestContext.Current.CancellationToken);

        updateId = await updatesQueue.GetLastUpdateIdAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, updateId);
    }

    private EfCoreUpdatesQueue GetService() => new(GetDbContext(), _busyChats);

    private static TestDbContext GetDbContext()
    {
        return new TestDbContext(new DbContextOptionsBuilder()
            .UseSqlite("Data Source=test.db;")
            .Options);
    }
}
