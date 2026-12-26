using System.Data.Common;
using System.Reflection;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Slotly.ArchitectureTests.Support;
using Slotly.Infrastructure.Persistence;

namespace Slotly.ArchitectureTests.TenantIsolation;

/// <summary>
/// Raw SQL bypasses the global query filters (BR-01, spec §2.2). The layer-3 model test cannot see it:
/// it inspects the EF model, and raw SQL never goes through the model. So this scan guards it instead.
/// <para>
/// Banned in production code (<c>src/</c>) outside the allow-list: EF's non-composable raw SQL
/// (<c>Database.SqlQuery*</c>, <c>Database.ExecuteSql*</c>), ADO.NET (<c>GetDbConnection</c>,
/// <c>SqlConnection</c>, <c>SqlCommand</c>, <c>CreateCommand</c>...) and Dapper. <c>DbSet.FromSql*</c> is
/// allowed: EF composes it as a subquery and the tenant filter still applies (CrossTenantReadTests proves it).
/// </para>
/// <para>
/// To add a raw-SQL file (sp_getapplock, reporting views...): its SQL must carry <c>TenantId</c> in the
/// WHERE clause by hand, it must get its own cross-tenant integration test, and the allow-list entry is a
/// security decision, called out explicitly in review, never slipped into an unrelated change.
/// </para>
/// </summary>
public sealed class RawSqlUsageTests
{
    private static readonly IReadOnlySet<string> BannedIdentifiers = new HashSet<string>(StringComparer.Ordinal)
    {
        // EF Core raw SQL that is NOT composed with query filters
        "SqlQuery", "SqlQueryRaw",
        "ExecuteSql", "ExecuteSqlAsync", "ExecuteSqlRaw", "ExecuteSqlRawAsync", "ExecuteSqlInterpolated", "ExecuteSqlInterpolatedAsync",

        // ADO.NET underneath EF
        "GetDbConnection", "CreateCommand", "SqlConnection", "SqlCommand", "SqlDataAdapter", "DbCommand",
        "CreateDbCommand", "CreateBatch", "CreateBatchCommand", "DbBatch", "DbBatchCommand", "SqlBatch", "SqlBatchCommand",
        "ExecuteReader", "ExecuteReaderAsync", "ExecuteScalar", "ExecuteScalarAsync", "ExecuteNonQuery", "ExecuteNonQueryAsync",

        // Dapper: every API hangs off its namespace
        "Dapper",
    };

    /// <summary>Repository-relative paths of production files allowed to use raw SQL. Each is a security decision.</summary>
    private static readonly IReadOnlySet<string> AllowedFiles = new HashSet<string>(StringComparer.Ordinal)
    {
        // SECURITY DECISION (phase 4, availability engine, 26 Dec 2026). Spec §2.3 wants all inputs of the slot
        // search in one round trip, and EF sends one query per round trip. Constraints kept by that file: it
        // accepts IQueryables only, never SQL text, so EF writes every command with the tenant filter in it; it
        // refuses a command without the filter's parameter for the current tenant; and AvailabilityIsolationTests
        // reaches for another tenant's rows through it. The test below holds it to the first of these.
        "src/Slotly.Infrastructure/Persistence/TenantQueryBatch.cs",

        // SECURITY DECISION (phase 5, booking lock, 26 Dec 2026). EF has no API for sp_getapplock, which spec §2.5
        // requires. Constraints kept by that file: its one statement touches no table, so there is no row of another
        // tenant to reach; every value is a parameter; and the tenant in the lock name comes from the tenant context,
        // never from the caller. BookingIsolationTests shows that one tenant's lock does not hold up another's booking.
        "src/Slotly.Infrastructure/Bookings/BookingSlotLock.cs",
    };

    [Fact]
    public void Production_code_contains_no_raw_SQL_outside_the_allow_list()
    {
        var offenders = Offenders(ProductionFiles().Select(path => (Relative(path), File.ReadAllText(path))));

        Assert.True(
            offenders.Count == 0,
            "Raw SQL bypasses the tenant query filter. It is banned outside the allow-listed files. Found:" +
            Environment.NewLine + string.Join(Environment.NewLine, offenders.Select(o => " - " + o)));
    }

    [Fact]
    public void Allow_list_entries_exist_and_are_production_code()
    {
        foreach (var allowed in AllowedFiles)
        {
            Assert.True(File.Exists(Path.Combine(RepositoryRoot.Path, allowed)), $"Allow-listed file does not exist: {allowed}");
            Assert.StartsWith("src/", allowed, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_query_batch_offers_no_way_to_pass_SQL_text()
    {
        var parameters = typeof(TenantQueryBatch).GetConstructors().Cast<MethodBase>().Concat(typeof(TenantQueryBatch).GetMethods())
            .Where(m => m.DeclaringType == typeof(TenantQueryBatch))
            .SelectMany(m => m.GetParameters()).ToList();

        Assert.Contains(parameters, p => p.ParameterType.Name.StartsWith("IQueryable", StringComparison.Ordinal));
        Assert.DoesNotContain(parameters, p => p.ParameterType == typeof(string) || p.ParameterType == typeof(FormattableString) || typeof(DbCommand).IsAssignableFrom(p.ParameterType));
    }

    [Fact]
    public void The_scan_is_not_vacuous()
    {
        var files = ProductionFiles().Select(Relative).ToList();

        Assert.Contains("src/Slotly.Infrastructure/Persistence/SlotlyDbContext.cs", files);
        Assert.Contains("src/Slotly.Infrastructure/Tenancy/TenantResolutionStore.cs", files);
    }

    /// <summary>
    /// Isolation suite case 7. CrossTenantIsolationSuite demonstrates a raw query leaking Tenant B's rows to
    /// Tenant A. Planted in production code, that exact source fails the same check that gates the build.
    /// </summary>
    [Fact]
    public void Isolation_7_the_raw_query_that_leaks_across_tenants_fails_the_build_check()
    {
        var leakingSource = File.ReadAllText(Path.Combine(
            RepositoryRoot.Path, "tests", "Slotly.IntegrationTests", "TenantIsolation", "CrossTenantIsolationSuite.cs"));

        var offenders = Offenders([("src/Slotly.Infrastructure/Reporting/PlantedLeak.cs", leakingSource)]);

        Assert.Contains(offenders, o => o.StartsWith("src/Slotly.Infrastructure/Reporting/PlantedLeak.cs:", StringComparison.Ordinal)
                                        && o.EndsWith("(SqlQuery)", StringComparison.Ordinal));
    }

    [Fact]
    public void Scanner_detects_every_raw_SQL_form_and_allows_filtered_queries()
    {
        const string source = """
            using Dapper;
            using Microsoft.EntityFrameworkCore;
            class C
            {
                async void M(SlotlyDbContext db)
                {
                    // db.Database.SqlQuery<long>($"...") in a comment is fine
                    var s = "ExecuteSqlRaw in a string is fine";
                    var ok1 = db.ProbeCustomers.Where(c => c.Name == "x").ToList();
                    var ok2 = db.ProbeCustomers.FromSql($"SELECT * FROM ProbeCustomers").ToList();
                    var a = db.Database.SqlQuery<long>($"SELECT TenantId AS Value FROM ProbeCustomers");
                    var b = db.Database.SqlQueryRaw<long>("SELECT 1");
                    await db.Database.ExecuteSqlAsync($"DELETE FROM ProbeCustomers");
                    db.Database.ExecuteSqlRaw("UPDATE ProbeCustomers SET Name = 'x'");
                    var conn = db.Database.GetDbConnection();
                    using var cmd = new Microsoft.Data.SqlClient.SqlCommand("SELECT 1");
                }
            }
            """;

        var lines = FindUsages(source).Select(u => u.Line).Distinct().Order().ToList();

        Assert.Equal([1, 11, 12, 13, 14, 15, 16], lines);
    }

    /// <summary>The build-gating check: every banned usage in a file that is not allow-listed.</summary>
    private static List<string> Offenders(IEnumerable<(string RelativePath, string Source)> files) =>
        files
            .Where(f => !AllowedFiles.Contains(f.RelativePath))
            .SelectMany(f => FindUsages(f.Source).Select(u => $"{f.RelativePath}:{u.Line} ({u.Identifier})"))
            .ToList();

    private static IEnumerable<string> ProductionFiles()
    {
        var separator = Path.DirectorySeparatorChar;
        return Directory.EnumerateFiles(Path.Combine(RepositoryRoot.Path, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains($"{separator}bin{separator}", StringComparison.Ordinal)
                        && !p.Contains($"{separator}obj{separator}", StringComparison.Ordinal));
    }

    private static List<(int Line, string Identifier)> FindUsages(string source) =>
        CSharpSyntaxTree.ParseText(source).GetRoot()
            .DescendantNodes()
            .OfType<SimpleNameSyntax>()
            .Where(n => BannedIdentifiers.Contains(n.Identifier.ValueText))
            .Select(n => (n.GetLocation().GetLineSpan().StartLinePosition.Line + 1, n.Identifier.ValueText))
            .Distinct()
            .ToList();

    private static string Relative(string path) =>
        Path.GetRelativePath(RepositoryRoot.Path, path).Replace('\\', '/');
}
