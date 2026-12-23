extern alias worker;

using System.Reflection;
using NetArchTest.Rules;

namespace FiscalDocuments.ArchitectureTests;

public class ArchitectureTests
{
    private const string Root = "FiscalDocuments";

    private static readonly Assembly Domain = typeof(Domain.FiscalDocument).Assembly;
    private static readonly Assembly Application = typeof(Application.DependencyInjection).Assembly;
    private static readonly Assembly Infrastructure = typeof(Infrastructure.DependencyInjection).Assembly;
    private static readonly Assembly Api = typeof(Program).Assembly;
    private static readonly Assembly Worker = typeof(worker::Program).Assembly;

    [Test]
    public void Projects_reference_only_the_allowed_layers()
    {
        ProjectReferences(Domain).ShouldBeEmpty();
        ProjectReferences(Application).ShouldBe([$"{Root}.Domain"]);
        ProjectReferences(Infrastructure).ShouldBe([$"{Root}.Application", $"{Root}.Domain"], ignoreOrder: true);
        ProjectReferences(Api).ShouldNotContain($"{Root}.Worker");
        ProjectReferences(Worker).ShouldNotContain($"{Root}.Api");
    }

    [Test]
    public void Domain_depends_only_on_the_base_class_library() =>
        Domain.GetReferencedAssemblies().Select(a => a.Name!).ShouldAllBe(name => name.StartsWith("System.", StringComparison.Ordinal));

    [Test]
    public void Application_does_not_know_technology_details() =>
        ShouldNotDependOn(Application, "Microsoft.EntityFrameworkCore", "Npgsql", "RabbitMQ", "Microsoft.AspNetCore", "Microsoft.Extensions.Hosting");

    [Test]
    public void Api_uses_infrastructure_only_for_composition()
    {
        ShouldNotDependOn(Api, "Microsoft.EntityFrameworkCore", "Npgsql", "RabbitMQ");
        var result = Types.InAssembly(Api).That().ResideInNamespace($"{Root}.Api").ShouldNot().HaveDependencyOn($"{Root}.Infrastructure").GetResult();
        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    [Test]
    public void Adapters_are_not_public()
    {
        var result = Types.InAssembly(Infrastructure)
            .That().ImplementInterface(typeof(Application.Abstractions.IDocumentStore))
            .Or().ImplementInterface(typeof(Application.Abstractions.IDocumentQueries))
            .Or().ImplementInterface(typeof(Application.Abstractions.ISummaryStore))
            .Or().HaveNameEndingWith("Publisher")
            .Or().HaveNameEndingWith("Consumer")
            .Should().NotBePublic().And().BeSealed()
            .GetResult();
        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    [Test]
    public void There_are_no_async_void_methods()
    {
        var offenders = new[] { Domain, Application, Infrastructure, Api, Worker }
            .SelectMany(a => a.GetTypes())
            .SelectMany(t => t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            .Where(m => m.ReturnType == typeof(void) && m.IsDefined(typeof(System.Runtime.CompilerServices.AsyncStateMachineAttribute)))
            .Select(m => $"{m.DeclaringType}.{m.Name}");
        offenders.ShouldBeEmpty();
    }

    private static string[] ProjectReferences(Assembly assembly) =>
        [.. assembly.GetReferencedAssemblies().Select(a => a.Name!).Where(name => name.StartsWith(Root, StringComparison.Ordinal))];

    private static void ShouldNotDependOn(Assembly assembly, params string[] dependencies)
    {
        var result = Types.InAssembly(assembly).ShouldNot().HaveDependencyOnAny(dependencies).GetResult();
        result.IsSuccessful.ShouldBeTrue(Describe(result));
    }

    private static string Describe(TestResult result) => string.Join(", ", result.FailingTypeNames ?? []);
}
