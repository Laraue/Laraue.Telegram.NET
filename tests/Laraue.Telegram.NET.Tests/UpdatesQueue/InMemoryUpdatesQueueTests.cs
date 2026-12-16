using Laraue.Telegram.NET.Core.Services;

namespace Laraue.Telegram.NET.Tests.UpdatesQueue;

public class InMemoryUpdatesQueueTests : UpdatesQueueContractTests
{
    private readonly InMemoryUpdatesQueue _queue = new();

    protected override IUpdatesQueue CreateQueue() => _queue;
}
