using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Infrastructure.Identity;
using PsicoSaaS.Infrastructure.Persistence;
using PsicoSaaS.Infrastructure.Tenancy;

namespace PsicoSaaS.Infrastructure.Seeding;

/// <summary>
/// Dados de demonstração EXCLUSIVAMENTE fictícios, executados apenas em Development.
/// Duas organizações permitem demonstrar o isolamento entre tenants e a troca de organização.
/// </summary>
public sealed partial class DevelopmentDataSeeder(
    AppDbContext db,
    UserManager<ApplicationUser> userManager,
    TenantContext tenantContext,
    TimeProvider timeProvider,
    ILogger<DevelopmentDataSeeder> logger)
{
    /// <summary>Senha dos usuários de demonstração (somente Development; documentada no README).</summary>
    public const string DemoPassword = "PsicoDemo#2026";

    public const string IndividualOrganizationName = "Consultório Ana Ribeiro (Demo)";
    public const string ClinicOrganizationName = "Clínica Bem-Estar (Demo)";

    private static readonly DemoUser Ana = new("ana.ribeiro@demo.psicosaas.test", "Ana Ribeiro");
    private static readonly DemoUser Carla = new("carla.mendes@demo.psicosaas.test", "Carla Mendes");
    private static readonly DemoUser Bruno = new("bruno.costa@demo.psicosaas.test", "Bruno Costa");
    private static readonly DemoUser Marina = new("recepcao@demo.psicosaas.test", "Marina Lopes");
    private static readonly DemoUser Rafael = new("financeiro@demo.psicosaas.test", "Rafael Souza");

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        var pending = await db.Database.GetPendingMigrationsAsync(cancellationToken);
        if (pending.Any())
        {
            LogPendingMigrations(logger);
            return;
        }

        if (await userManager.FindByEmailAsync(Ana.Email) is not null)
        {
            return;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var ana = await CreateUserAsync(Ana, now);
        var carla = await CreateUserAsync(Carla, now);
        var bruno = await CreateUserAsync(Bruno, now);
        var marina = await CreateUserAsync(Marina, now);
        var rafael = await CreateUserAsync(Rafael, now);

        // Organização A: consultório individual.
        var individual = new Organization(IndividualOrganizationName, OrganizationType.Individual, now);
        db.Organizations.Add(individual);
        await AddMembershipsAsync(individual, now, cancellationToken,
            (ana, [OrganizationRole.Owner, OrganizationRole.Psychologist]));

        // Organização B: clínica com papéis distintos. Ana também atende nela (troca de organização).
        var clinic = new Organization(ClinicOrganizationName, OrganizationType.Clinic, now);
        db.Organizations.Add(clinic);
        await AddMembershipsAsync(clinic, now, cancellationToken,
            (carla, [OrganizationRole.Owner, OrganizationRole.ClinicAdmin]),
            (bruno, [OrganizationRole.Psychologist]),
            (ana, [OrganizationRole.Psychologist]),
            (marina, [OrganizationRole.Receptionist]),
            (rafael, [OrganizationRole.Financial]));

        await transaction.CommitAsync(cancellationToken);
        tenantContext.Clear();
        LogSeeded(logger);
    }

    private async Task<ApplicationUser> CreateUserAsync(DemoUser demo, DateTime now)
    {
        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = demo.Email,
            Email = demo.Email,
            EmailConfirmed = true,
            FullName = demo.FullName,
            CreatedAtUtc = now,
        };

        var result = await userManager.CreateAsync(user, DemoPassword);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("Falha ao criar usuário de demonstração: "
                + string.Join(" ", result.Errors.Select(e => e.Description)));
        }

        return user;
    }

    private async Task AddMembershipsAsync(
        Organization organization,
        DateTime now,
        CancellationToken cancellationToken,
        params (ApplicationUser User, OrganizationRole[] Roles)[] members)
    {
        // Escritas tenant-owned exigem organização ativa; o seed a define explicitamente.
        var owner = members[0];
        var ownerMembership = new OrganizationMembership(organization.Id, owner.User.Id, owner.Roles, now);
        tenantContext.Set(new TenantInfo(organization.Id, owner.User.Id, ownerMembership.Id, owner.Roles.ToHashSet()));

        db.OrganizationMemberships.Add(ownerMembership);
        foreach (var (user, roles) in members.Skip(1))
        {
            db.OrganizationMemberships.Add(new OrganizationMembership(organization.Id, user.Id, roles, now));
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    [LoggerMessage(EventId = 9001, Level = LogLevel.Warning,
        Message = "Seed de desenvolvimento ignorado: há migrations pendentes. Execute 'dotnet ef database update'.")]
    private static partial void LogPendingMigrations(ILogger logger);

    [LoggerMessage(EventId = 9002, Level = LogLevel.Information,
        Message = "Seed de desenvolvimento aplicado (dados fictícios).")]
    private static partial void LogSeeded(ILogger logger);

    private sealed record DemoUser(string Email, string FullName);
}
