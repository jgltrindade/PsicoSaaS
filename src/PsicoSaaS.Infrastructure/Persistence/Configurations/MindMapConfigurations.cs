using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Domain.Entities;

namespace PsicoSaaS.Infrastructure.Persistence.Configurations;

internal sealed class PatientMindMapConfiguration : IEntityTypeConfiguration<PatientMindMap>
{
    public void Configure(EntityTypeBuilder<PatientMindMap> builder)
    {
        builder.ToTable("PatientMindMaps");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.HasAlternateKey(m => new { m.OrganizationId, m.Id });

        // Documento criptografado (texto Base64Url do Data Protection): longtext.
        builder.Property(m => m.ContentProtected).IsRequired();
        builder.Property(m => m.Version).IsConcurrencyToken();

        builder.HasIndex(m => new { m.OrganizationId, m.PatientId })
            .IsUnique()
            .HasDatabaseName(UniqueConstraints.MindMapPerPatient);

        builder.HasOne<Patient>()
            .WithMany()
            .HasForeignKey(m => new { m.OrganizationId, m.PatientId })
            .HasPrincipalKey(p => new { p.OrganizationId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<OrganizationMembership>()
            .WithMany()
            .HasForeignKey(m => new { m.OrganizationId, m.UpdatedByUserId })
            .HasPrincipalKey(om => new { om.OrganizationId, om.UserId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class MindMapImageConfiguration : IEntityTypeConfiguration<MindMapImage>
{
    public void Configure(EntityTypeBuilder<MindMapImage> builder)
    {
        builder.ToTable("MindMapImages");
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever();
        builder.HasAlternateKey(i => new { i.OrganizationId, i.Id });

        // Bytes criptografados (até 5 MB antes da proteção): longblob.
        builder.Property(i => i.ContentProtected).IsRequired().HasColumnType("longblob");
        builder.Property(i => i.ContentType).HasMaxLength(MindMapImage.ContentTypeMaxLength).IsRequired();

        builder.HasIndex(i => new { i.OrganizationId, i.PatientId, i.CreatedAtUtc });

        builder.HasOne<Patient>()
            .WithMany()
            .HasForeignKey(i => new { i.OrganizationId, i.PatientId })
            .HasPrincipalKey(p => new { p.OrganizationId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<OrganizationMembership>()
            .WithMany()
            .HasForeignKey(i => new { i.OrganizationId, i.UploadedByUserId })
            .HasPrincipalKey(om => new { om.OrganizationId, om.UserId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
