using System.Linq.Expressions;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Domain.Common;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Exceptions;
using PsicoSaaS.Infrastructure.Identity;

namespace PsicoSaaS.Infrastructure.Persistence;

/// <summary>
/// Contexto único (Identity + domínio). Isolamento multi-tenant em duas camadas:
/// <list type="number">
/// <item>Filtro global nomeado <see cref="TenantFilter"/> em toda entidade <see cref="ITenantOwned"/>.</item>
/// <item>Validação em <c>SaveChanges</c>: inclusões, alterações e exclusões só na organização ativa.</item>
/// </list>
/// Usos de <c>IgnoreQueryFilters</c> são restritos a autenticação/resolução de tenant (sempre
/// restritos ao usuário autenticado), à busca do convite pelo hash do próprio token, ao seed e à
/// verificação offline de dados protegidos (linha de comando, sem endpoint HTTP).
/// </summary>
public sealed class AppDbContext : IdentityUserContext<ApplicationUser, Guid>
{
    public const string TenantFilter = "Tenant";

    private readonly ITenantContext _tenantContext;

    public AppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenantContext)
        : base(options)
    {
        _tenantContext = tenantContext;
    }

    public DbSet<Organization> Organizations => Set<Organization>();

    public DbSet<OrganizationMembership> OrganizationMemberships => Set<OrganizationMembership>();

    public DbSet<OrganizationMembershipRole> OrganizationMembershipRoles => Set<OrganizationMembershipRole>();

    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    /// <summary>Não é tenant-owned (pode não ter organização): consultas aplicam a visibilidade explicitamente.</summary>
    public DbSet<SecurityEvent> SecurityEvents => Set<SecurityEvent>();

    public DbSet<Patient> Patients => Set<Patient>();

    public DbSet<PatientProfessionalAssignment> PatientProfessionalAssignments => Set<PatientProfessionalAssignment>();

    public DbSet<Appointment> Appointments => Set<Appointment>();

    public DbSet<ClinicalRecord> ClinicalRecords => Set<ClinicalRecord>();

    public DbSet<ClinicalRecordAddendum> ClinicalRecordAddenda => Set<ClinicalRecordAddendum>();

    public DbSet<AudioRecording> AudioRecordings => Set<AudioRecording>();

    public DbSet<PatientMindMap> PatientMindMaps => Set<PatientMindMap>();

    public DbSet<MindMapImage> MindMapImages => Set<MindMapImage>();

    public DbSet<Charge> Charges => Set<Charge>();

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<WhatsAppMessage> WhatsAppMessages => Set<WhatsAppMessage>();

    public DbSet<OrganizationUnit> OrganizationUnits => Set<OrganizationUnit>();

    public DbSet<OrganizationInvitation> OrganizationInvitations => Set<OrganizationInvitation>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    /// <summary>
    /// Organização usada pelos filtros globais. Sem tenant resolvido, vale <see cref="Guid.Empty"/>
    /// e nenhuma linha tenant-owned é retornada (falha segura).
    /// </summary>
    public Guid CurrentOrganizationId => _tenantContext.Current?.OrganizationId ?? Guid.Empty;

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnforceTenantIsolation();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        EnforceTenantIsolation();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<NullableUtcDateTimeConverter>();
        configurationBuilder.Properties<decimal>().HavePrecision(12, 2);
        configurationBuilder.Properties<DateOnly>().HaveConversion<DateOnlyConverter>().HaveColumnType("date");
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        ApplyTenantQueryFilters(builder);
    }

    private void ApplyTenantQueryFilters(ModelBuilder builder)
    {
        var tenantOwnedTypes = builder.Model.GetEntityTypes()
            .Where(t => t.BaseType is null && typeof(ITenantOwned).IsAssignableFrom(t.ClrType))
            .Select(t => t.ClrType)
            .ToList();

        foreach (var clrType in tenantOwnedTypes)
        {
            // e => e.OrganizationId == this.CurrentOrganizationId
            // A referência ao contexto é parametrizada pelo EF a cada instância/requisição.
            var entity = Expression.Parameter(clrType, "e");
            var body = Expression.Equal(
                Expression.Property(entity, nameof(ITenantOwned.OrganizationId)),
                Expression.Property(Expression.Constant(this), nameof(CurrentOrganizationId)));

            builder.Entity(clrType).HasQueryFilter(TenantFilter, Expression.Lambda(body, entity));
        }
    }

    private void EnforceTenantIsolation()
    {
        var activeOrganizationId = _tenantContext.Current?.OrganizationId;

        foreach (var entry in ChangeTracker.Entries<ITenantOwned>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached)
            {
                continue;
            }

            if (activeOrganizationId is null)
            {
                throw new TenantIsolationException("Operação de escrita sem organização ativa.");
            }

            var organizationProperty = entry.Property(e => e.OrganizationId);

            switch (entry.State)
            {
                case EntityState.Added:
                    if (organizationProperty.CurrentValue == Guid.Empty)
                    {
                        organizationProperty.CurrentValue = activeOrganizationId.Value;
                    }
                    else if (organizationProperty.CurrentValue != activeOrganizationId.Value)
                    {
                        throw new TenantIsolationException("Tentativa de gravar dados em outra organização.");
                    }

                    break;

                case EntityState.Modified:
                case EntityState.Deleted:
                    if (organizationProperty.OriginalValue != activeOrganizationId.Value
                        || organizationProperty.CurrentValue != activeOrganizationId.Value)
                    {
                        throw new TenantIsolationException("Tentativa de alterar dados de outra organização.");
                    }

                    break;
            }
        }
    }
}
