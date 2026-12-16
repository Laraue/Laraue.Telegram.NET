using Laraue.Telegram.NET.Authentication.Services;
using Moq;
using Xunit;

namespace Laraue.Telegram.NET.Tests.Authentication;

public class UserServiceTests
{
    private static readonly TelegramData Data = new(1, "user", null, null, null);

    private readonly Mock<ITelegramUserQueryService<Guid>> _queryService = new();

    private Task<LoginResponse<Guid>> LoginAsync()
        => new UserService<Guid>(_queryService.Object).LoginOrRegisterAsync(Data);

    [Fact]
    public async Task LoginOrRegister_ShouldReturnTheUser_WhenAnotherCallHasCreatedItFirst()
    {
        var userId = Guid.NewGuid();
        _queryService
            .SetupSequence(x => x.FindUserIdAsync(Data.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync((TelegramUserId<Guid>?)null)
            .ReturnsAsync(new TelegramUserId<Guid>(userId));
        _queryService
            .Setup(x => x.CreateAsync(Data, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Duplicate"));

        var response = await LoginAsync();

        Assert.Equal(userId, response.UserId);
        Assert.False(response.IsCreated);
    }

    [Fact]
    public async Task LoginOrRegister_ShouldThrowTheCreationError_WhenThereIsStillNoUser()
    {
        var error = new InvalidOperationException("Storage is unavailable");
        _queryService
            .Setup(x => x.CreateAsync(Data, It.IsAny<CancellationToken>()))
            .ThrowsAsync(error);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(LoginAsync);

        Assert.Same(error, thrown);
    }
}
