using Telegram.Bot.Types;

namespace Laraue.Telegram.NET.Core.Extensions;

/// <summary>
/// Extensions to work with telegram <see cref="Update"/>.
/// </summary>
public static class UpdateExtensions
{
    /// <param name="update"></param>
    extension(Update update)
    {
        /// <summary>
        /// Get user from the telegram <see cref="Update"/>.
        /// </summary>
        public User? GetUser()
        {
            return update.Message?.GetUser()
                ?? update.EditedMessage?.GetUser()
                ?? update.CallbackQuery?.GetUser()
                ?? update.InlineQuery?.GetUser();
        }
        
        /// <summary>
        /// Get chat from the telegram <see cref="Update"/>.
        /// </summary>
        public long? TryGetChatId()
        {
            return update.Message?.Chat.Id
                ?? update.EditedMessage?.Chat.Id
                ?? update.CallbackQuery?.Message?.Chat.Id
                ?? update.ChannelPost?.Chat.Id
                ?? update.EditedChannelPost?.Chat.Id
                ?? update.BusinessMessage?.Chat.Id
                ?? update.EditedBusinessMessage?.Chat.Id
                ?? update.DeletedBusinessMessages?.Chat.Id
                ?? update.MessageReaction?.Chat.Id
                ?? update.MessageReactionCount?.Chat.Id
                ?? update.MyChatMember?.Chat.Id
                ?? update.ChatMember?.Chat.Id
                ?? update.ChatJoinRequest?.Chat.Id
                ?? update.ChatBoost?.Chat.Id
                ?? update.RemovedChatBoost?.Chat.Id;
        }

        /// <summary>
        /// The key the updates queue orders by: updates with the same key are processed one by one. It is the
        /// chat id; for an update without a chat, such as an inline query or a payment, the user id, which equals
        /// the id of the user's private chat with the bot. 0 when there is neither.
        /// </summary>
        public long GetQueueChatId()
        {
            return update.TryGetChatId()
                ?? update.GetUser()?.Id
                ?? update.ChosenInlineResult?.From.Id
                ?? update.ShippingQuery?.From.Id
                ?? update.PreCheckoutQuery?.From.Id
                ?? update.PurchasedPaidMedia?.From.Id
                ?? update.PollAnswer?.User?.Id
                ?? update.PollAnswer?.VoterChat?.Id
                ?? update.BusinessConnection?.User.Id
                ?? 0;
        }
        
        /// <summary>
        /// Get user id from the telegram <see cref="Update"/>.
        /// </summary>
        public long GetUserId()
        {
            return update.GetUser().GetId();
        }
    }

    /// <summary>
    /// Get user from the telegram <see cref="Message"/>.
    /// </summary>
    public static User? GetUser(this Message message)
    {
        return message.From;
    }
    
    /// <summary>
    /// Get user from the telegram <see cref="CallbackQuery"/>.
    /// </summary>
    public static User? GetUser(this CallbackQuery callbackQuery)
    {
        return callbackQuery.From;
    }
    
    /// <summary>
    /// Get user from the telegram <see cref="InlineQuery"/>.
    /// </summary>
    public static User? GetUser(this InlineQuery inlineQuery)
    {
        return inlineQuery.From;
    }
    
    /// <summary>
    /// Get user id from the telegram <see cref="User"/>.
    /// </summary>
    public static long GetId(this User? user)
    {
        return user?.Id ?? throw new InvalidOperationException();
    }
}