namespace Laraue.Telegram.NET.Authentication.Services;

/// <summary>
/// Maps a Telegram account to the system user it belongs to. Implemented by the consuming
/// application - the library itself never needs the system user's shape, only its identifier.
/// </summary>
/// <typeparam name="TUserKey">Type of the system user identifier.</typeparam>
public interface ITelegramUserQueryService<TUserKey>
    where TUserKey : IEquatable<TUserKey>
{
    /// <summary>
    /// Finds the system user linked to the passed telegram id. Returns null if there is none yet.
    /// </summary>
    Task<TelegramUserId<TUserKey>?> FindUserIdAsync(
        long telegramId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a new system user for the Telegram account described by <paramref name="telegramData"/>.
    /// What (if anything) to store from the Telegram profile is up to the implementation.
    /// </summary>
    /// <remarks>
    /// It can be called concurrently for one Telegram id: a user writing in two chats at once, or to two
    /// application instances, is registered by both. It must not create a second user then, e.g. thanks to a
    /// unique index on the Telegram id. It is fine to fail: when the user can be found after the failure, the
    /// library uses them. A failed call must leave nothing pending to be saved later, such as an entity still
    /// tracked by an EF Core <c>DbContext</c>.
    /// </remarks>
    /// <returns>Identifier of the created user.</returns>
    Task<TUserKey> CreateAsync(
        TelegramData telegramData,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates what the implementation stores from the Telegram profile of an existing user, since users change
    /// their names and usernames. Called at most once per
    /// <see cref="TelegramAuthenticationOptions.ProfileSyncInterval"/> for a user. Does nothing by default.
    /// </summary>
    Task UpdateAsync(
        TUserKey userId,
        TelegramData telegramData,
        CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }
}

/// <summary>
/// Identifier of a system user found by <see cref="ITelegramUserQueryService{TUserKey}.FindUserIdAsync"/>.
/// A wrapper rather than a bare <typeparamref name="TUserKey"/>, so "not found" can be expressed as
/// null for value-type keys (e.g. <see cref="Guid"/>) too.
/// </summary>
public sealed record TelegramUserId<TUserKey>(TUserKey Id)
    where TUserKey : IEquatable<TUserKey>;
