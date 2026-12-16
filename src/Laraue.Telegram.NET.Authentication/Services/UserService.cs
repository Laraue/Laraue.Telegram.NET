namespace Laraue.Telegram.NET.Authentication.Services;

public class UserService<TKey> : IUserService<TKey>
    where TKey : IEquatable<TKey>
{
    private readonly ITelegramUserQueryService<TKey> _telegramUserQueryService;

    public UserService(
        ITelegramUserQueryService<TKey> telegramUserQueryService)
    {
        _telegramUserQueryService = telegramUserQueryService;
    }
    
    /// <inheritdoc />
    public async Task<LoginResponse<TKey>> LoginOrRegisterAsync(
        TelegramData telegramData,
        CancellationToken cancellationToken = default)
    {
        var existingUser = await _telegramUserQueryService.FindUserIdAsync(telegramData.Id, cancellationToken);
        if (existingUser is not null)
            return new LoginResponse<TKey>(existingUser.Id);
        
        try
        {
            var userId = await _telegramUserQueryService.CreateAsync(telegramData, cancellationToken);
            return new LoginResponse<TKey>(userId) { IsCreated = true };
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // A user writing in two chats at once, or to two application instances, is registered by both,
            // and one of the calls fails on the user the other one has created.
            var createdUser = await _telegramUserQueryService.FindUserIdAsync(telegramData.Id, cancellationToken);
            if (createdUser is null)
                throw;

            return new LoginResponse<TKey>(createdUser.Id);
        }
    }

    /// <inheritdoc />
    public Task UpdateProfileAsync(
        TKey userId,
        TelegramData telegramData,
        CancellationToken cancellationToken = default)
    {
        return _telegramUserQueryService.UpdateAsync(userId, telegramData, cancellationToken);
    }
}
