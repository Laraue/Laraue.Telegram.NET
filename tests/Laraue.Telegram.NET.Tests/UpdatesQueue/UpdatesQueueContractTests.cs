using Laraue.Telegram.NET.Core.Services;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Xunit;

namespace Laraue.Telegram.NET.Tests.UpdatesQueue;

/// <summary>
/// The claiming rules every updates queue has to follow.
/// </summary>
public abstract class UpdatesQueueContractTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Returns a new queue instance over the same stored updates, as a new DI scope does.
    /// </summary>
    protected abstract IUpdatesQueue CreateQueue();

    [Fact]
    public async Task ClaimNext_ShouldNotReturnBusyChat_UntilClaimIsDisposed()
    {
        await CreateQueue().AddAsync([Message(1, chatId: 10), Message(2, chatId: 10), Message(3, chatId: 20)], Token);

        var first = await ClaimAsync();
        var second = await ClaimAsync();

        Assert.Equal(1, first!.Update.Id);
        Assert.Equal(3, second!.Update.Id);
        Assert.Null(await ClaimAsync());

        await first.SetProcessedAsync(Token);
        await first.DisposeAsync();

        await using var third = await ClaimAsync();
        Assert.Equal(2, third!.Update.Id);

        await second.DisposeAsync();
    }

    [Fact]
    public async Task Dispose_ShouldReturnUpdateToQueue_WhenNoResultIsSet()
    {
        await CreateQueue().AddAsync([Message(1, chatId: 10)], Token);

        var first = await ClaimAsync();
        await first!.DisposeAsync();

        await using var second = await ClaimAsync();
        Assert.Equal(1, second!.Update.Id);

        // Disposing the old claim again must not release the chat of the new one.
        await first.DisposeAsync();
        Assert.Null(await ClaimAsync());
    }

    [Fact]
    public async Task SetFailed_ShouldRemoveUpdateFromQueue_Always()
    {
        await CreateQueue().AddAsync([Message(1, chatId: 10)], Token);

        await using (var claim = await ClaimAsync())
        {
            await claim!.SetFailedAsync("Boom", null, Token);
        }

        Assert.Null(await ClaimAsync());
    }

    [Fact]
    public async Task ClaimNext_ShouldGiveDifferentChats_WhenCalledConcurrently()
    {
        await CreateQueue().AddAsync(
            Enumerable.Range(1, 20).Select(id => Message(id, chatId: id % 5)),
            Token);

        var claims = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Run(ClaimAsync, Token)));

        var ids = claims.Where(c => c is not null).Select(c => c!.Update.Id).Order().ToArray();
        Assert.Equal([1, 2, 3, 4, 5], ids);

        foreach (var claim in claims.OfType<IUpdateClaim>())
        {
            await claim.DisposeAsync();
        }
    }

    private Task<IUpdateClaim?> ClaimAsync() => CreateQueue().ClaimNextAsync(Token);

    protected static Update Message(int id, long chatId) => new()
    {
        Id = id,
        Message = new Message { Chat = new Chat { Id = chatId, Type = ChatType.Private } },
    };
}
