using System.Reflection;
using NetArchTest.Rules;

namespace SecureLearn.ArchitectureTests;

// Enforces the onion rule: inner rings never depend on outer rings (BACKEND_RULES.md §2).
public sealed class LayerDependencyTests
{
    private static readonly Assembly Domain = typeof(SecureLearn.Domain.AssemblyMarker).Assembly;
    private static readonly Assembly Application = typeof(SecureLearn.Application.DependencyInjection).Assembly;
    private static readonly Assembly Infrastructure = typeof(SecureLearn.Infrastructure.DependencyInjection).Assembly;
    private static readonly Assembly Web = typeof(Program).Assembly;

    // "Microsoft.AspNetCore.Identity" (IdentityUser/IdentityRole base classes) is the one accepted exception
    // (BACKEND_RULES.md section 2), so the rest of ASP.NET Core is listed by namespace instead of one broad prefix.
    [Fact]
    public void Domain_must_not_depend_on_outer_layers_or_frameworks() =>
        AssertNoDependency(Domain,
            "SecureLearn.Application", "SecureLearn.Infrastructure", "SecureLearn.Web",
            "Microsoft.EntityFrameworkCore", "Npgsql", "Serilog",
            "Microsoft.AspNetCore.Mvc", "Microsoft.AspNetCore.Http", "Microsoft.AspNetCore.Builder",
            "Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Authorization",
            "Microsoft.AspNetCore.Authentication", "Microsoft.AspNetCore.Antiforgery",
            "Microsoft.AspNetCore.DataProtection", "Microsoft.AspNetCore.Identity.EntityFrameworkCore");

    [Fact]
    public void Application_must_not_depend_on_Infrastructure_Web_or_EF() =>
        AssertNoDependency(Application,
            "SecureLearn.Infrastructure", "SecureLearn.Web",
            "Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", "Npgsql", "Serilog");

    [Fact]
    public void Infrastructure_must_not_depend_on_Web() =>
        AssertNoDependency(Infrastructure, "SecureLearn.Web");

    [Fact]
    public void Controllers_must_not_use_DbContext_or_repositories_directly()
    {
        var result = Types.InAssembly(Web)
            .That().ResideInNamespaceStartingWith("SecureLearn.Web.Controllers")
            .ShouldNot().HaveDependencyOnAny(
                "Microsoft.EntityFrameworkCore",
                "SecureLearn.Infrastructure.Persistence")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(Failing(result));
    }

    private static void AssertNoDependency(Assembly assembly, params string[] forbidden)
    {
        var result = Types.InAssembly(assembly).ShouldNot().HaveDependencyOnAny(forbidden).GetResult();
        result.IsSuccessful.ShouldBeTrue(Failing(result));
    }

    private static string Failing(TestResult result) =>
        "Violating types: " + string.Join(", ", result.FailingTypeNames ?? []);
}
