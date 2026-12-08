using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Infrastructure.Identity;
using PsicoSaaS.Infrastructure.Persistence;
using PsicoSaaS.Infrastructure.Tenancy;

namespace PsicoSaaS.Infrastructure.Seeding.Demo;

/// <summary>Contagens de uma organização da massa de demonstração (sem nenhum conteúdo clínico).</summary>
public sealed record DemoOrganizationCounts(
    string Name,
    string Scenario,
    int Members,
    int Psychologists,
    int Patients,
    int Appointments,
    int ClinicalRecords,
    int Charges,
    int Payments,
    int Invitations);

/// <summary>Resultado do comando <c>--seed-demo-data</c>.</summary>
public sealed record DemoSeedResult(
    bool Blocked,
    IReadOnlyList<string> Created,
    IReadOnlyList<string> Skipped,
    int UsersCreated,
    IReadOnlyList<DemoOrganizationCounts> Organizations);

/// <summary>Resultado do comando <c>--reset-demo-data</c>.</summary>
public sealed record DemoResetResult(IReadOnlyList<string> RemovedOrganizations, int RemovedUsers, int RemovedAudioFiles);

/// <summary>
/// Massa de demonstração para portfólio e testes funcionais (ADR-035). Grava o que o
/// <see cref="DemoDataGenerator"/> monta com as regras do domínio: usuários pelo <see cref="UserManager{TUser}"/>
/// (senha só como hash), texto clínico protegido pelo <see cref="IClinicalDataProtector"/> e cada organização
/// numa transação própria, com ela como organização ativa (o <c>SaveChanges</c> recusa gravar em outra).
/// Idempotente: organização do catálogo que já existe é pulada; nada fora do catálogo é alterado.
/// Não envia e-mail nem WhatsApp e não chama nenhuma integração externa.
/// </summary>
public sealed partial class DemoDataSeeder(
    AppDbContext db,
    UserManager<ApplicationUser> userManager,
    TenantContext tenantContext,
    IClinicalDataProtector protector,
    IAudioStorage audioStorage,
    TimeProvider timeProvider,
    ILogger<DemoDataSeeder> logger)
{
    /// <summary>Senha de todos os usuários da demonstração (a mesma do seed pequeno, documentada no README).</summary>
    public const string Password = DevelopmentDataSeeder.DemoPassword;

    public static IReadOnlyList<string> OrganizationNames { get; } = DemoCatalog.Organizations.Select(o => o.Name).ToList();

    private static readonly string[] CatalogEmails = DemoCatalog.Organizations.SelectMany(o => o.Members).Select(m => m.Email).Distinct().ToArray();

    public async Task<DemoSeedResult> SeedAsync(CancellationToken cancellationToken)
    {
        if ((await db.Database.GetPendingMigrationsAsync(cancellationToken)).Any())
        {
            LogPendingMigrations(logger);
            return new DemoSeedResult(Blocked: true, [], [], 0, []);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var existing = (await db.Organizations
            .Where(o => OrganizationNames.Contains(o.Name))
            .Select(o => o.Name)
            .ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
        var userIds = await LoadCatalogUserIdsAsync(cancellationToken);

        // Agenda já gravada dos profissionais da demonstração: quem atende em duas organizações não fica com horários sobrepostos.
        var knownIds = userIds.Values.ToList();
        var busy = await db.Appointments
            .IgnoreQueryFilters([AppDbContext.TenantFilter])
            .Where(a => knownIds.Contains(a.ProfessionalUserId))
            .Select(a => new { a.ProfessionalUserId, a.StartsAtUtc, a.EndsAtUtc })
            .ToListAsync(cancellationToken);

        var generator = new DemoDataGenerator(now, protector.ProtectText, busy.Select(b => (b.ProfessionalUserId, b.StartsAtUtc, b.EndsAtUtc)));
        var created = new List<string>();
        var skipped = new List<string>();
        var usersCreated = 0;

        foreach (var spec in DemoCatalog.Organizations)
        {
            if (existing.Contains(spec.Name))
            {
                // Gerada e descartada: mantém nomes únicos e a agenda compartilhada iguais aos de uma execução completa.
                generator.Generate(spec, email => userIds.TryGetValue(email, out var id) ? id : Guid.NewGuid());
                skipped.Add(spec.Name);
                continue;
            }

            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            foreach (var member in spec.Members.Where(m => !userIds.ContainsKey(m.Email)))
            {
                userIds[member.Email] = await CreateUserAsync(member, now);
                usersCreated++;
            }

            var data = generator.Generate(spec, email => userIds[email]);
            await SaveAsync(spec, data, userIds, cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            db.ChangeTracker.Clear();
            tenantContext.Clear();
            created.Add(spec.Name);
            LogOrganizationSeeded(logger, spec.Name, data.Patients.Count, data.Appointments.Count, data.ClinicalRecords.Count, data.Charges.Count, data.Payments.Count);
        }

        return new DemoSeedResult(Blocked: false, created, skipped, usersCreated, await CountAsync(cancellationToken));
    }

    /// <summary>Contagens por organização do catálogo presente no banco.</summary>
    public async Task<IReadOnlyList<DemoOrganizationCounts>> CountAsync(CancellationToken cancellationToken)
    {
        var organizations = await db.Organizations
            .Where(o => OrganizationNames.Contains(o.Name))
            .Select(o => new { o.Id, o.Name })
            .ToListAsync(cancellationToken);

        var result = new List<DemoOrganizationCounts>();
        foreach (var spec in DemoCatalog.Organizations)
        {
            var organization = organizations.SingleOrDefault(o => o.Name == spec.Name);
            if (organization is null)
            {
                continue;
            }

            var id = organization.Id;
            result.Add(new DemoOrganizationCounts(
                spec.Name,
                spec.Scenario,
                await Tenant<OrganizationMembership>().CountAsync(m => m.OrganizationId == id, cancellationToken),
                await Tenant<OrganizationMembershipRole>().CountAsync(r => r.OrganizationId == id && r.Role == OrganizationRole.Psychologist, cancellationToken),
                await Tenant<Patient>().CountAsync(p => p.OrganizationId == id, cancellationToken),
                await Tenant<Appointment>().CountAsync(a => a.OrganizationId == id, cancellationToken),
                await Tenant<ClinicalRecord>().CountAsync(r => r.OrganizationId == id, cancellationToken),
                await Tenant<Charge>().CountAsync(c => c.OrganizationId == id, cancellationToken),
                await Tenant<Payment>().CountAsync(p => p.OrganizationId == id, cancellationToken),
                await Tenant<OrganizationInvitation>().CountAsync(i => i.OrganizationId == id, cancellationToken)));
        }

        return result;
    }

    /// <summary>
    /// Organizações que o <see cref="ResetAsync"/> apagaria: nome do catálogo E todos os membros com um dos e-mails
    /// do catálogo. Uma organização do catálogo com qualquer outro membro nunca é apagada.
    /// </summary>
    public async Task<IReadOnlyList<DemoOrganizationCounts>> PreviewResetAsync(CancellationToken cancellationToken)
    {
        var removable = (await FindRemovableAsync(cancellationToken)).Select(o => o.Name).ToHashSet(StringComparer.Ordinal);
        return (await CountAsync(cancellationToken)).Where(c => removable.Contains(c.Name)).ToList();
    }

    /// <summary>
    /// Apaga SOMENTE a massa de demonstração (ver <see cref="PreviewResetAsync"/>): os dados das organizações do
    /// catálogo, inclusive auditoria e áudios criados por quem usou a demo, e os usuários do catálogo que não
    /// pertencem a mais nenhuma organização. Exige confirmação explícita de quem chama (comando
    /// <c>--reset-demo-data</c>). Organização por organização, cada uma numa transação.
    /// </summary>
    public async Task<DemoResetResult> ResetAsync(CancellationToken cancellationToken)
    {
        var removed = new List<string>();
        var audioFiles = 0;

        foreach (var (organizationId, name) in await FindRemovableAsync(cancellationToken))
        {
            tenantContext.Set(new TenantInfo(organizationId, Guid.Empty, Guid.Empty, new HashSet<OrganizationRole>()));
            var storageKeys = await db.AudioRecordings.Select(a => a.StorageKey).ToListAsync(cancellationToken);

            await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
            {
                // Ordem das chaves estrangeiras (todas Restrict): dependentes primeiro. O filtro de tenant restringe cada exclusão a esta organização.
                await db.WhatsAppMessages.ExecuteDeleteAsync(cancellationToken);
                await db.Payments.ExecuteDeleteAsync(cancellationToken);
                await db.Charges.ExecuteDeleteAsync(cancellationToken);
                await db.ClinicalRecordAddenda.ExecuteDeleteAsync(cancellationToken);
                await db.AudioRecordings.ExecuteDeleteAsync(cancellationToken);
                await db.ClinicalRecords.ExecuteDeleteAsync(cancellationToken);
                await db.MindMapImages.ExecuteDeleteAsync(cancellationToken);
                await db.PatientMindMaps.ExecuteDeleteAsync(cancellationToken);
                await db.Appointments.ExecuteDeleteAsync(cancellationToken);
                await db.PatientProfessionalAssignments.ExecuteDeleteAsync(cancellationToken);
                await db.Patients.ExecuteDeleteAsync(cancellationToken);
                await db.OrganizationInvitations.ExecuteDeleteAsync(cancellationToken);
                await db.OrganizationUnits.ExecuteDeleteAsync(cancellationToken);
                await db.AuditLogs.ExecuteDeleteAsync(cancellationToken);
                await db.OrganizationMembershipRoles.ExecuteDeleteAsync(cancellationToken);
                await db.OrganizationMemberships.ExecuteDeleteAsync(cancellationToken);
                await db.RefreshTokens.Where(t => t.OrganizationId == organizationId).ExecuteDeleteAsync(cancellationToken);
                await db.SecurityEvents.Where(e => e.OrganizationId == organizationId).ExecuteDeleteAsync(cancellationToken);
                await db.Organizations.Where(o => o.Id == organizationId).ExecuteDeleteAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }

            // Arquivos depois do commit: se algo falhar aqui, sobra só arquivo criptografado sem uso.
            foreach (var key in storageKeys)
            {
                await audioStorage.DeleteAsync(key, cancellationToken);
                audioFiles++;
            }

            tenantContext.Clear();
            removed.Add(name);
        }

        var removedUsers = 0;
        var allMemberships = Tenant<OrganizationMembership>();
        var orphanUsers = await db.Users
            .Where(u => CatalogEmails.Contains(u.Email!) && !allMemberships.Any(m => m.UserId == u.Id))
            .ToListAsync(cancellationToken);
        foreach (var user in orphanUsers)
        {
            await db.SecurityEvents.Where(e => e.UserId == user.Id).ExecuteDeleteAsync(cancellationToken);
            var result = await userManager.DeleteAsync(user);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException("Falha ao remover usuário de demonstração: " + string.Join(" ", result.Errors.Select(e => e.Description)));
            }

            removedUsers++;
        }

        LogReset(logger, removed.Count, removedUsers);
        return new DemoResetResult(removed, removedUsers, audioFiles);
    }

    private async Task<List<(Guid Id, string Name)>> FindRemovableAsync(CancellationToken cancellationToken)
    {
        var allMemberships = Tenant<OrganizationMembership>();
        var candidates = await db.Organizations
            .Where(o => OrganizationNames.Contains(o.Name))
            .Select(o => new
            {
                o.Id,
                o.Name,
                OnlyDemoMembers = allMemberships
                    .Where(m => m.OrganizationId == o.Id)
                    .All(m => db.Users.Any(u => u.Id == m.UserId && CatalogEmails.Contains(u.Email!))),
            })
            .ToListAsync(cancellationToken);

        return candidates.Where(c => c.OnlyDemoMembers).Select(c => (c.Id, c.Name)).ToList();
    }

    private async Task SaveAsync(DemoOrganizationSpec spec, DemoOrganizationData data, Dictionary<string, Guid> userIds, CancellationToken cancellationToken)
    {
        db.Organizations.Add(data.Organization);
        tenantContext.Set(new TenantInfo(data.Organization.Id, userIds[spec.Owner.Email], Guid.Empty, spec.Owner.Roles.ToHashSet()));

        db.OrganizationMemberships.AddRange(data.Memberships);
        db.OrganizationUnits.AddRange(data.Units);
        db.OrganizationInvitations.AddRange(data.Invitations);
        db.Patients.AddRange(data.Patients);
        db.PatientProfessionalAssignments.AddRange(data.Assignments);
        db.Appointments.AddRange(data.Appointments);
        db.ClinicalRecords.AddRange(data.ClinicalRecords);
        db.ClinicalRecordAddenda.AddRange(data.Addenda);
        db.Charges.AddRange(data.Charges);
        db.Payments.AddRange(data.Payments);
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<Dictionary<string, Guid>> LoadCatalogUserIdsAsync(CancellationToken cancellationToken) =>
        await db.Users
            .Where(u => CatalogEmails.Contains(u.Email!))
            .ToDictionaryAsync(u => u.Email!, u => u.Id, StringComparer.OrdinalIgnoreCase, cancellationToken);

    /// <summary>Conta criada na data em que a pessoa entrou na primeira organização do catálogo.</summary>
    private async Task<Guid> CreateUserAsync(DemoMember member, DateTime now)
    {
        var joinedAt = DemoCatalog.Organizations
            .SelectMany(o => o.Members.Where(m => m.Email == member.Email).Select(m => DemoDataGenerator.MemberJoinedAt(o, m, now)))
            .Min();
        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = member.Email,
            Email = member.Email,
            EmailConfirmed = true,
            FullName = member.FullName,
            CreatedAtUtc = joinedAt,
        };

        var result = await userManager.CreateAsync(user, Password);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("Falha ao criar usuário de demonstração: " + string.Join(" ", result.Errors.Select(e => e.Description)));
        }

        return user.Id;
    }

    private IQueryable<T> Tenant<T>()
        where T : class => db.Set<T>().IgnoreQueryFilters([AppDbContext.TenantFilter]);

    [LoggerMessage(EventId = 9101, Level = LogLevel.Warning,
        Message = "Massa de demonstração não aplicada: há migrations pendentes. Execute 'dotnet ef database update'.")]
    private static partial void LogPendingMigrations(ILogger logger);

    [LoggerMessage(EventId = 9102, Level = LogLevel.Information,
        Message = "Massa de demonstração: {Organization} criada ({Patients} pacientes, {Appointments} consultas, {Records} registros clínicos protegidos, {Charges} cobranças, {Payments} pagamentos).")]
    private static partial void LogOrganizationSeeded(ILogger logger, string organization, int patients, int appointments, int records, int charges, int payments);

    [LoggerMessage(EventId = 9103, Level = LogLevel.Warning,
        Message = "Massa de demonstração removida: {Organizations} organizações e {Users} usuários.")]
    private static partial void LogReset(ILogger logger, int organizations, int users);
}
