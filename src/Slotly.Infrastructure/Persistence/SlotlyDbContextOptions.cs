using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Slotly.Infrastructure.Persistence;

/// <summary>
/// The one place DbContext options are built, used by DI, the design-time factory and the integration
/// tests, so tests exercise exactly the production configuration.
/// </summary>
public static class SlotlyDbContextOptions
{
    public static DbContextOptionsBuilder Configure(DbContextOptionsBuilder options, string connectionString, params IInterceptor[] interceptors)
    {
        options.UseSqlServer(connectionString, sql =>
        {
            sql.MigrationsAssembly(typeof(SlotlyDbContext).Assembly.FullName);
            sql.MigrationsHistoryTable("__EFMigrationsHistory");
        });

        if (interceptors.Length > 0)
        {
            options.AddInterceptors(interceptors);
        }

        return options;
    }
}
