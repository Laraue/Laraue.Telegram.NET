namespace Laraue.Telegram.NET.Core;

/// <summary>
/// Options for Telegram.NET client.
/// </summary>
public class TelegramNetOptions
{
    /// <summary>
    /// Bot token.
    /// </summary>
    public required string Token { get; init; }
    
    /// <summary>
    /// Webhook url for the bot. When the field is filled webhook mode could be run,
    /// otherwise long pooling mode only supported.
    /// </summary>
    public string? WebhookUrl { get; init; }
    
    /// <summary>
    /// The count of messages to request when long pooling mode is used.
    /// </summary>
    public int? LongPoolingBatchSize { get; init; }
    
    /// <summary>
    /// The interval between long pooling cycles in milliseconds.
    /// </summary>
    public int? LongPoolingInterval { get; init; }

    /// <summary>
    /// How many seconds Telegram holds a getUpdates request open waiting for new updates, when long pooling
    /// mode is used. While nobody writes to the bot it makes one request per this period instead of one per
    /// <see cref="LongPoolingInterval"/>; a new update still arrives immediately. 0 means short polling,
    /// 30 seconds when not set.
    /// </summary>
    public int? LongPoolingTimeout { get; init; }

    /// <summary>
    /// How many milliseconds a getUpdates request may take beyond <see cref="LongPoolingTimeout"/> before it
    /// is abandoned as hung and retried, when long pooling mode is used.
    /// </summary>
    public int LongPoolingTimeoutGrace { get; init; } = 15_000;

    /// <summary>
    /// The longest wait in milliseconds between retries while Telegram is unreachable, when long pooling
    /// mode is used. 1 minute when not set.
    /// </summary>
    public int? LongPoolingMaxRetryInterval { get; init; }
    
    /// <summary>
    /// How many stored updates are processed at once. Only updates of different chats run in parallel.
    /// Each one uses its own queue instance, and with it usually a database connection.
    /// </summary>
    public int TelegramUpdatesMaxParallel { get; init; } = 4;
    
    /// <summary>
    /// How long, in milliseconds, to wait before looking into the storage again when it has no updates to process.
    /// </summary>
    public int TelegramUpdatesPoolInterval { get; init; }
}