using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Infrastructure.Identity;

namespace PsicoSaaS.Infrastructure.Persistence.Configurations;

internal sealed class OrganizationConfiguration : IEntityTypeConfiguration<Organization>
{
    public void Configure(EntityTypeBuilder<Organization> builder)
    {
        builder.ToTable("Organizations");
        builder.HasKey(o => o.Id);
        builder.Property(o => o.Id).ValueGeneratedNever();
        builder.Property(o => o.Name).HasMaxLength(Organization.NameMaxLength).IsRequired();
        builder.Property(o => o.Type).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(o => o.PaymentInstructions).HasMaxLength(Organization.PaymentInstructionsMaxLength);
    }
}

internal sealed class OrganizationMembershipConfiguration : IEntityTypeConfiguration<OrganizationMembership>
{
    public void Configure(EntityTypeBuilder<OrganizationMembership> builder)
    {
        builder.ToTable("OrganizationMemberships");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();

        // Chaves alternativas compostas: permitem FKs (OrganizationId, X) a partir de entidades
        // dependentes, impedindo no próprio banco referências entre organizações diferentes.
        builder.HasAlternateKey(m => new { m.OrganizationId, m.Id });
        builder.HasAlternateKey(m => new { m.OrganizationId, m.UserId });

        builder.HasIndex(m => m.UserId);

        builder.HasOne(m => m.Organization)
            .WithMany()
            .HasForeignKey(m => m.OrganizationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(m => m.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(m => m.Roles)
            .WithOne()
            .HasForeignKey(r => new { r.OrganizationId, r.MembershipId })
            .HasPrincipalKey(m => new { m.OrganizationId, m.Id })
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(m => m.Roles).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class OrganizationMembershipRoleConfiguration : IEntityTypeConfiguration<OrganizationMembershipRole>
{
    public void Configure(EntityTypeBuilder<OrganizationMembershipRole> builder)
    {
        builder.ToTable("OrganizationMembershipRoles");
        builder.HasKey(r => new { r.MembershipId, r.Role });
        builder.Property(r => r.Role).HasConversion<string>().HasMaxLength(32).IsRequired();
    }
}

internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.ToTable("AuditLogs");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Action).HasMaxLength(AuditLog.ActionMaxLength).IsRequired();
        builder.Property(a => a.EntityName).HasMaxLength(AuditLog.EntityNameMaxLength).IsRequired();
        builder.Property(a => a.EntityId).HasMaxLength(AuditLog.EntityIdMaxLength);
        builder.Property(a => a.MetadataJson).HasMaxLength(4000);

        builder.HasIndex(a => new { a.OrganizationId, a.OccurredAtUtc });

        builder.HasOne<Organization>()
            .WithMany()
            .HasForeignKey(a => a.OrganizationId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
