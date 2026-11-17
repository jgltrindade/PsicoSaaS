using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PsicoSaaS.Domain.Entities;

namespace PsicoSaaS.Infrastructure.Persistence.Configurations;

internal sealed class ClinicalRecordConfiguration : IEntityTypeConfiguration<ClinicalRecord>
{
    public void Configure(EntityTypeBuilder<ClinicalRecord> builder)
    {
        builder.ToTable("ClinicalRecords");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.HasAlternateKey(r => new { r.OrganizationId, r.Id });

        // Payload criptografado (texto Base64Url do Data Protection): coluna longtext.
        builder.Property(r => r.ContentProtected).IsRequired();
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(20).IsRequired();

        builder.HasIndex(r => new { r.OrganizationId, r.PatientId, r.CreatedAtUtc });

        // No máximo um registro por consulta (o MySQL permite vários NULL no índice único).
        builder.HasIndex(r => new { r.OrganizationId, r.AppointmentId }).IsUnique();

        builder.HasOne<Patient>()
            .WithMany()
            .HasForeignKey(r => new { r.OrganizationId, r.PatientId })
            .HasPrincipalKey(p => new { p.OrganizationId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Appointment>()
            .WithMany()
            .HasForeignKey(r => new { r.OrganizationId, r.AppointmentId })
            .HasPrincipalKey(a => new { a.OrganizationId, a.Id })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<OrganizationMembership>()
            .WithMany()
            .HasForeignKey(r => new { r.OrganizationId, r.AuthorUserId })
            .HasPrincipalKey(m => new { m.OrganizationId, m.UserId })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(r => r.Addenda)
            .WithOne()
            .HasForeignKey(a => new { a.OrganizationId, a.ClinicalRecordId })
            .HasPrincipalKey(r => new { r.OrganizationId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.Navigation(r => r.Addenda).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class ClinicalRecordAddendumConfiguration : IEntityTypeConfiguration<ClinicalRecordAddendum>
{
    public void Configure(EntityTypeBuilder<ClinicalRecordAddendum> builder)
    {
        builder.ToTable("ClinicalRecordAddenda");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.ContentProtected).IsRequired();
        builder.Property(a => a.ReasonProtected).IsRequired();

        builder.HasOne<OrganizationMembership>()
            .WithMany()
            .HasForeignKey(a => new { a.OrganizationId, a.AuthorUserId })
            .HasPrincipalKey(m => new { m.OrganizationId, m.UserId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AudioRecordingConfiguration : IEntityTypeConfiguration<AudioRecording>
{
    public void Configure(EntityTypeBuilder<AudioRecording> builder)
    {
        builder.ToTable("AudioRecordings");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.ContentType).HasMaxLength(AudioRecording.ContentTypeMaxLength).IsRequired();
        builder.Ignore(a => a.IsDeleted);

        builder.HasIndex(a => a.StorageKey).IsUnique();
        builder.HasIndex(a => new { a.OrganizationId, a.AppointmentId });

        builder.HasOne<Patient>()
            .WithMany()
            .HasForeignKey(a => new { a.OrganizationId, a.PatientId })
            .HasPrincipalKey(p => new { p.OrganizationId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Appointment>()
            .WithMany()
            .HasForeignKey(a => new { a.OrganizationId, a.AppointmentId })
            .HasPrincipalKey(ap => new { ap.OrganizationId, ap.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<OrganizationMembership>()
            .WithMany()
            .HasForeignKey(a => new { a.OrganizationId, a.AuthorUserId })
            .HasPrincipalKey(m => new { m.OrganizationId, m.UserId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
