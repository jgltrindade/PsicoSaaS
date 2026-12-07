using System.Reflection;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Organizations;
using PsicoSaaS.Domain.Entities;

namespace PsicoSaaS.Tests.Unit;

/// <summary>
/// Guarda das fronteiras atuais (ADR-027): Domain e Application não podem depender de EF Core, ASP.NET Core,
/// Identity ou Infrastructure. A migração dos casos de uso para Application parte desta base.
/// </summary>
public sealed class ArchitectureTests
{
    private static readonly string[] ForbiddenPrefixes =
    [
        "Microsoft.EntityFrameworkCore",
        "MySql.",
        "Microsoft.AspNetCore",
        "Microsoft.Extensions.Identity",
        "PsicoSaaS.Infrastructure",
        "PsicoSaaS.Api",
    ];

    [Theory]
    [InlineData(typeof(Patient))]
    [InlineData(typeof(ITenantContext))]
    public void Inner_layers_do_not_reference_persistence_or_web_frameworks(Type marker)
    {
        var references = marker.Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();

        var violations = references.Where(name => ForbiddenPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal))).ToList();

        Assert.True(violations.Count == 0, $"{marker.Assembly.GetName().Name} referencia: {string.Join(", ", violations)}");
    }

    [Fact]
    public void Domain_does_not_depend_on_application()
    {
        var references = typeof(Patient).Assembly.GetReferencedAssemblies().Select(a => a.Name);
        Assert.DoesNotContain("PsicoSaaS.Application", references);
    }

    /// <summary>Módulos já migrados para Application (ADR-027). Cada fase acrescenta a interface do seu módulo.</summary>
    public static TheoryData<Type> MigratedModules => new()
    {
        typeof(IOrganizationUnitService),
        typeof(PsicoSaaS.Application.Finance.IFinanceService),
        typeof(PsicoSaaS.Application.WhatsApp.IWhatsAppService),
        typeof(PsicoSaaS.Application.WhatsApp.IOrganizationSettingsService),
        typeof(PsicoSaaS.Application.MindMaps.IMindMapService),
    };

    [Theory]
    [MemberData(nameof(MigratedModules))]
    public void Migrated_use_cases_live_in_application_and_not_in_infrastructure(Type serviceInterface)
    {
        bool Implements(Type t) => t is { IsClass: true, IsAbstract: false } && serviceInterface.IsAssignableFrom(t);

        Assert.Single(typeof(ITenantContext).Assembly.GetTypes(), Implements);
        Assert.DoesNotContain(typeof(PsicoSaaS.Infrastructure.DependencyInjection).Assembly.GetTypes(), Implements);
    }

    [Fact]
    public void Use_cases_in_application_receive_only_abstractions()
    {
        // Casos de uso dependem de portas (interfaces) e de TimeProvider; nunca de classes concretas de persistência.
        var useCases = typeof(ITenantContext).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && t.Name.EndsWith("UseCases", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(useCases);

        var concreteDependencies = useCases
            .SelectMany(t => t.GetConstructors().SelectMany(c => c.GetParameters()), (t, p) => (UseCase: t.Name, p.ParameterType))
            .Where(d => !d.ParameterType.IsInterface && d.ParameterType != typeof(TimeProvider))
            .Select(d => $"{d.UseCase} → {d.ParameterType.Name}")
            .ToList();
        Assert.Empty(concreteDependencies);
    }

    [Fact]
    public void Payment_gateway_is_only_an_extension_point_without_simulated_confirmation()
    {
        // Especificação §10.2: interface futura, sem simular confirmação bancária. Uma implementação só deve
        // surgir junto com a integração real (webhook assinado e idempotente), revisando este teste.
        var gateway = typeof(PsicoSaaS.Application.Finance.IPaymentGateway);
        Assembly[] assemblies = [gateway.Assembly, typeof(PsicoSaaS.Infrastructure.DependencyInjection).Assembly, typeof(Program).Assembly];

        var implementations = assemblies.SelectMany(a => a.GetTypes())
            .Where(t => t is { IsClass: true, IsAbstract: false } && gateway.IsAssignableFrom(t))
            .Select(t => t.FullName)
            .ToList();

        Assert.True(gateway.IsInterface);
        Assert.Empty(implementations);
    }
}
