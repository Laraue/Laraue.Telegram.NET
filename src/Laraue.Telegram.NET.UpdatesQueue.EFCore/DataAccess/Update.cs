using Microsoft.EntityFrameworkCore;

namespace Laraue.Telegram.NET.UpdatesQueue.EFCore.DataAccess;

[Index(nameof(ChatId), nameof(Id))]
public class Update
{
    /// <summary>
    /// Telegram update identifier.
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// The chat the update belongs to, updates of one chat are processed one by one.
    /// </summary>
    public long ChatId { get; set; }

    /// <summary>
    /// Serialized body to update.
    /// </summary>
    public string Body { get; set; } = string.Empty;
}