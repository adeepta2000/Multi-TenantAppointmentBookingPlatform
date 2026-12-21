using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Slotly.ArchitectureTests.Support;

namespace Slotly.ArchitectureTests.TenantIsolation;

/// <summary>
/// IgnoreQueryFilters() switches off tenant isolation for a query. It is BANNED everywhere except an
/// explicitly named set of platform-admin files (BR-01, spec §2.2).
/// <para>
/// The scan parses every C# file in the repository with Roslyn and looks for the identifier itself,
/// so it catches extension calls, static calls (<c>EntityFrameworkQueryableExtensions.IgnoreQueryFilters(q)</c>),
/// method groups and the EF 10 named overload, while ignoring comments and string literals.
/// </para>
/// </summary>
public sealed class IgnoreQueryFiltersUsageTests
{
    private const string BannedMethod = "IgnoreQueryFilters";

    /// <summary>
    /// Repository-relative paths (forward slashes) of the ONLY files allowed to call IgnoreQueryFilters.
    /// Each must be a platform-admin or tenant-resolution query that legitimately spans tenants.
    /// <para>
    /// ADDING A FILE HERE IS A SECURITY DECISION. Call it out explicitly in the change description and
    /// review it on its own; never slip it into an unrelated change.
    /// </para>
    /// </summary>
    private static readonly IReadOnlySet<string> AllowedFiles = new HashSet<string>(StringComparer.Ordinal)
    {
        // SECURITY DECISION (phase 1, tenant resolution middleware, 14 Dec 2026). Resolution maps a host,
        // API-key prefix or token tenant id to a tenant BEFORE any tenant is known, so it cannot run under
        // the tenant filter. Constraints kept by that file: it ignores only the named tenant filter, every
        // query is keyed by a platform-unique handle, and results are projected to ResolvedTenant (ids,
        // plan, status), never tenant data.
        "src/Slotly.Infrastructure/Tenancy/TenantResolutionStore.cs",
    };

    [Fact]
    public void IgnoreQueryFilters_appears_only_in_allow_listed_platform_admin_files()
    {
        var offenders = SourceFiles()
            .SelectMany(path => FindUsages(File.ReadAllText(path)).Select(line => (Path: Relative(path), Line: line)))
            .Where(u => !AllowedFiles.Contains(u.Path))
            .Select(u => $"{u.Path}:{u.Line}")
            .ToList();

        Assert.True(
            offenders.Count == 0,
            $"{BannedMethod}() is banned outside the allow-listed platform-admin files. Found:" +
            Environment.NewLine + string.Join(Environment.NewLine, offenders.Select(o => " - " + o)));
    }

    [Fact]
    public void Allow_list_entries_exist_and_are_production_code()
    {
        // A stale entry would silently pre-authorise whatever file is created at that path later.
        foreach (var allowed in AllowedFiles)
        {
            Assert.True(File.Exists(Path.Combine(RepositoryRoot.Path, allowed)), $"Allow-listed file does not exist: {allowed}");
            Assert.StartsWith("src/", allowed, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_scan_is_not_vacuous()
    {
        var files = SourceFiles().Select(Relative).ToList();

        Assert.Contains("src/Slotly.Infrastructure/Persistence/SlotlyDbContext.cs", files);
        Assert.Contains("tests/Slotly.ArchitectureTests/TenantIsolation/IgnoreQueryFiltersUsageTests.cs", files);
    }

    [Fact]
    public void Scanner_detects_every_call_form_and_ignores_comments_and_strings()
    {
        const string source = """
            using Microsoft.EntityFrameworkCore;
            class C
            {
                void M(System.Linq.IQueryable<object> q)
                {
                    // IgnoreQueryFilters() in a comment is fine
                    var s = "IgnoreQueryFilters() in a string is fine";
                    var a = q.IgnoreQueryFilters();
                    var b = EntityFrameworkQueryableExtensions.IgnoreQueryFilters(q);
                    var c = q.IgnoreQueryFilters(["TenantIsolation"]);
                    System.Func<System.Linq.IQueryable<object>, System.Linq.IQueryable<object>> d = EntityFrameworkQueryableExtensions.IgnoreQueryFilters;
                }
            }
            """;

        Assert.Equal([8, 9, 10, 11], FindUsages(source));
    }

    private static IEnumerable<string> SourceFiles()
    {
        var separator = Path.DirectorySeparatorChar;
        return new[] { "src", "tests" }
            .Select(d => Path.Combine(RepositoryRoot.Path, d))
            .Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "*.cs", SearchOption.AllDirectories))
            .Where(p => !p.Contains($"{separator}bin{separator}", StringComparison.Ordinal)
                        && !p.Contains($"{separator}obj{separator}", StringComparison.Ordinal));
    }

    private static List<int> FindUsages(string source) =>
        CSharpSyntaxTree.ParseText(source).GetRoot()
            .DescendantNodes()
            .OfType<SimpleNameSyntax>()
            .Where(n => n.Identifier.ValueText == BannedMethod)
            .Select(n => n.GetLocation().GetLineSpan().StartLinePosition.Line + 1)
            .Distinct()
            .ToList();

    private static string Relative(string path) =>
        Path.GetRelativePath(RepositoryRoot.Path, path).Replace('\\', '/');
}
