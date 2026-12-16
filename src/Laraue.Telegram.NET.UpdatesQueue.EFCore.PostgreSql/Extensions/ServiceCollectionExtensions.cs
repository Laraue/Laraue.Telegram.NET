using Laraue.Telegram.NET.Core.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Laraue.Telegram.NET.UpdatesQueue.EFCore.PostgreSql.Extensions;

public static class ServiceCollectionExtensions
{
    extension(IServiceCollection serviceCollection)
    {
        /// <summary>
        /// Store taken telegram requests to a queue in PostgreSQL using EF Core, which several application
        /// instances can process.
        /// </summary>
        public IServiceCollection AddEfCorePostgreSqlUpdatesQueue<TDbContext>()
            where TDbContext : class, IUpdatesQueueDbContext
        {
            return serviceCollection
                .AddScoped<IUpdatesQueueDbContext, TDbContext>()
                .AddScoped<IUpdatesQueue, EfCorePostgreSqlUpdatesQueue>();
        }
    }
}
