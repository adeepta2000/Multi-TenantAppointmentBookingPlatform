using Assembly = System.Reflection.Assembly;
using ArchUnitNET.Domain;
using ArchUnitNET.Domain.Dependencies;
using ArchUnitNET.Fluent;
using ArchUnitNET.Loader;
using ArchUnitNET.xUnitV3;
using Slotly.Application.Abstractions.Tenancy;
using Slotly.Domain.Tenancy;
using Slotly.Infrastructure.Persistence;
using Slotly.Shared.Ids;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace Slotly.ArchitectureTests.Layering;

/// <summary>
/// Clean layering (CLAUDE.md, Solution structure): Domain &lt;- Application &lt;- Infrastructure &lt;- Api.
/// Domain depends on nothing: no EF Core, no ASP.NET Core, no Redis, no Hangfire.
/// </summary>
public sealed class LayeringArchitectureTests
{
    private static readonly Assembly SharedAssembly = typeof(PublicIds).Assembly;
    private static readonly Assembly DomainAssembly = typeof(Tenant).Assembly;
    private static readonly Assembly ApplicationAssembly = typeof(ITenantContext).Assembly;
    private static readonly Assembly InfrastructureAssembly = typeof(SlotlyDbContext).Assembly;
    private static readonly Assembly ApiAssembly = typeof(Program).Assembly;

    private static readonly Architecture Architecture = new ArchLoader()
        .LoadAssemblies(SharedAssembly, DomainAssembly, ApplicationAssembly, InfrastructureAssembly, ApiAssembly)
        .Build();

    private static readonly IObjectProvider<IType> Shared = Types().That().ResideInAssembly(SharedAssembly).As("Shared");
    private static readonly IObjectProvider<IType> Domain = Types().That().ResideInAssembly(DomainAssembly).As("Domain");
    private static readonly IObjectProvider<IType> ApplicationLayer = Types().That().ResideInAssembly(ApplicationAssembly).As("Application");
    private static readonly IObjectProvider<IType> Infrastructure = Types().That().ResideInAssembly(InfrastructureAssembly).As("Infrastructure");
    private static readonly IObjectProvider<IType> Api = Types().That().ResideInAssembly(ApiAssembly).As("Api");

    // Framework namespaces, matched against referenced (not loaded) types too.
    private static readonly IObjectProvider<IType> EfCore = Framework("Microsoft.EntityFrameworkCore");
    private static readonly IObjectProvider<IType> AspNetCore = Framework("Microsoft.AspNetCore");
    private static readonly IObjectProvider<IType> MicrosoftExtensions = Framework("Microsoft.Extensions");
    private static readonly IObjectProvider<IType> SqlClient = Framework("Microsoft.Data");
    private static readonly IObjectProvider<IType> Redis = Framework("StackExchange.Redis");
    private static readonly IObjectProvider<IType> Hangfire = Framework("Hangfire");

    [Fact]
    public void Domain_does_not_depend_on_outer_layers()
    {
        Types().That().Are(Domain).Should()
            .NotDependOnAny(ApplicationLayer)
            .AndShould().NotDependOnAny(Infrastructure)
            .AndShould().NotDependOnAny(Api)
            .Because("Domain is the innermost layer")
            .Check(Architecture);
    }

    [Fact]
    public void Domain_does_not_depend_on_any_framework_or_infrastructure_library()
    {
        Types().That().Are(Domain).Should()
            .NotDependOnAny(EfCore)
            .AndShould().NotDependOnAny(AspNetCore)
            .AndShould().NotDependOnAny(MicrosoftExtensions)
            .AndShould().NotDependOnAny(SqlClient)
            .AndShould().NotDependOnAny(Redis)
            .AndShould().NotDependOnAny(Hangfire)
            .Because("Domain is pure C#: inputs in, results out")
            .Check(Architecture);
    }

    [Fact]
    public void Shared_kernel_depends_on_no_Slotly_layer_and_no_framework()
    {
        Types().That().Are(Shared).Should()
            .NotDependOnAny(Domain)
            .AndShould().NotDependOnAny(ApplicationLayer)
            .AndShould().NotDependOnAny(Infrastructure)
            .AndShould().NotDependOnAny(Api)
            .AndShould().NotDependOnAny(EfCore)
            .AndShould().NotDependOnAny(AspNetCore)
            .AndShould().NotDependOnAny(MicrosoftExtensions)
            .Because("Domain may reference the shared kernel only because it is as pure as Domain")
            .Check(Architecture);
    }

    [Fact]
    public void Application_does_not_depend_on_Infrastructure_Api_or_persistence_frameworks()
    {
        Types().That().Are(ApplicationLayer).Should()
            .NotDependOnAny(Infrastructure)
            .AndShould().NotDependOnAny(Api)
            .AndShould().NotDependOnAny(EfCore)
            .AndShould().NotDependOnAny(AspNetCore)
            .AndShould().NotDependOnAny(SqlClient)
            .AndShould().NotDependOnAny(Redis)
            .AndShould().NotDependOnAny(Hangfire)
            .Check(Architecture);
    }

    [Fact]
    public void Infrastructure_does_not_depend_on_Api()
    {
        Types().That().Are(Infrastructure).Should().NotDependOnAny(Api).Check(Architecture);
    }

    [Fact]
    public void Domain_assembly_references_only_the_BCL_and_the_shared_kernel()
    {
        // Belt and braces for the ArchUnitNET rules: checked at the assembly-reference level.
        var references = DomainAssembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();
        var unexpected = references
            .Where(n => n != SharedAssembly.GetName().Name && n != "netstandard" && !n.StartsWith("System", StringComparison.Ordinal))
            .ToList();

        Assert.True(unexpected.Count == 0, "Domain references: " + string.Join(", ", unexpected));
    }

    [Fact]
    public void Domain_and_Application_never_read_the_system_clock()
    {
        // Rule 2: inject TimeProvider; never DateTime.Now/UtcNow in domain or application code.
        Types().That().Are(Domain).Or().Are(ApplicationLayer).Should()
            .FollowCustomCondition(DoesNotReadSystemClock, "not read the system clock", "reads the system clock")
            .Because("time-dependent logic must take an injected TimeProvider so it is testable")
            .Check(Architecture);
    }

    [Fact]
    public void System_clock_rule_detects_a_violation()
    {
        // Test of the test: the rule above must actually fire on a type that reads the clock.
        var fixtureArchitecture = new ArchLoader().LoadAssemblies(typeof(ClockReadingFixture).Assembly).Build();

        var rule = Types().That().HaveFullName(typeof(ClockReadingFixture).FullName!).Should()
            .FollowCustomCondition(DoesNotReadSystemClock, "not read the system clock", "reads the system clock");

        Assert.False(rule.HasNoViolations(fixtureArchitecture));
    }

    [Fact]
    public void Framework_dependency_rules_detect_a_violation()
    {
        // Test of the test: the framework providers must match referenced (unloaded) types, or the
        // Domain/Application rules above would pass vacuously. Infrastructure and Application DO use them.
        // (Api is not used here: ArchUnitNET does not see dependencies inside top-level statements.)
        Assert.False(Types().That().Are(Infrastructure).Should().NotDependOnAny(EfCore).HasNoViolations(Architecture));
        Assert.False(Types().That().Are(ApplicationLayer).Should().NotDependOnAny(MicrosoftExtensions).HasNoViolations(Architecture));

        // ...and the layer providers match real Slotly types: Infrastructure does depend on Application.
        Assert.False(Types().That().Are(Infrastructure).Should().NotDependOnAny(ApplicationLayer).HasNoViolations(Architecture));
    }

    private static readonly string[] SystemClockMembers =
    [
        "System.DateTime::get_Now()",
        "System.DateTime::get_UtcNow()",
        "System.DateTime::get_Today()",
        "System.DateTimeOffset::get_Now()",
        "System.DateTimeOffset::get_UtcNow()",
    ];

    // MethodMembers() only covers loaded assemblies, so BCL members are matched on the call dependency.
    private static bool DoesNotReadSystemClock(IType type) =>
        !type.Dependencies.OfType<MethodCallDependency>()
            .Any(call => SystemClockMembers.Any(m => call.TargetMember.FullName.EndsWith(m, StringComparison.Ordinal)));

    private static IObjectProvider<IType> Framework(string rootNamespace) =>
        Types(true).That().ResideInNamespaceMatching($@"^{rootNamespace.Replace(".", @"\.", StringComparison.Ordinal)}(\..+)?$").As(rootNamespace);
}

internal static class ClockReadingFixture
{
    public static DateTime Now() => DateTime.UtcNow;
}
