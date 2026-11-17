using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Domain.Entities;

namespace PsicoSaaS.Infrastructure.Persistence.Configurations;

internal sealed class OrganizationUnitConfiguration : IEntityTypeConfiguration<OrganizationUnit>
{
    public void Configure(EntityTypeBuilder<OrganizationUnit> builder)
    {
        builder.ToTable("OrganizationUnits");
        builder.HasKey(u => u.Id);
        builder.Property(u => u.Id).ValueGeneratedNever();
        builder.HasAlternateKey(u => new { u.OrganizationId, u.Id });
        builder.Property(u => u.Name).HasMaxLength(OrganizationUnit.NameMaxLength).IsRequired();
        builder.Property(u => u.Address).HasMaxLength(OrganizationUnit.AddressMaxLength);
        builder.HasIndex(u => new { u.OrganizationId, u.Name }).IsUnique().HasDatabaseName(UniqueConstraints.UnitNamePerOrganization);

        builder.HasOne<Organization>()
            .WithMany()
            .HasForeignKey(u => u.OrganizationId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
