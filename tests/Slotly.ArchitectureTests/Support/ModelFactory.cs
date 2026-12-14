using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Infrastructure.Persistence;

namespace Slotly.ArchitectureTests.Support;

internal static class ModelFactory
{
    /// <summary>
    /// The full design-time model of the real <see cref="SlotlyDbContext"/>, built exactly as production
    /// builds it. No database connection is opened.
    /// </summary>
    public static IModel SlotlyDesignTimeModel()
    {
        var options = new DbContextOptionsBuilder<SlotlyDbContext>();
        SlotlyDbContextOptions.Configure(options, "Server=model-only;Database=model-only;Trusted_Connection=True");
        using var context = new SlotlyDbContext(options.Options, new TenantContext());
        return context.GetService<IDesignTimeModel>().Model;
    }
}
