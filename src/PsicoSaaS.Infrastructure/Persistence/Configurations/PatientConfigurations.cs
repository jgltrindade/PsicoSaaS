using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PsicoSaaS.Domain.Entities;

namespace PsicoSaaS.Infrastructure.Persistence.Configurations;

internal sealed class PatientConfiguration : IEntityTypeConfiguration<Patient>
{
    public void Configure(EntityTypeBuilder<Patient> builder)
    {
        builder.ToTable("Patients");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();

        // Permite FKs compostas (OrganizationId, PatientId) a partir de vínculos, consultas, cobranças etc.
        builder.HasAlternateKey(p => new { p.OrganizationId, p.Id });

        builder.Property(p => p.FullName).HasMaxLength(Patient.FullNameMaxLength).IsRequired();
        builder.Property(p => p.Phone).HasMaxLength(Patient.PhoneMaxLength).IsRequired();
        builder.Property(p => p.Email).HasMaxLength(Patient.EmailMaxLength);
        builder.Property(p => p.Cpf).HasMaxLength(Patient.CpfLength).IsFixedLength();
        builder.Property(p => p.EmergencyContactName).HasMaxLength(Patient.FullNameMaxLength);
        builder.Property(p => p.EmergencyContactPhone).HasMaxLength(Patient.PhoneMaxLength);
        builder.Property(p => p.AdministrativeNotes).HasMaxLength(Patient.AdministrativeNotesMaxLength);
        builder.Property(p => p.Status).HasConversion<string>().HasMaxLength(20).IsRequired();

        builder.HasIndex(p => new { p.OrganizationId, p.FullName });
        builder.HasIndex(p => new { p.OrganizationId, p.Phone });

        // CPF único por organização (o MySQL permite vários NULL em índice único).
        builder.HasIndex(p => new { p.OrganizationId, p.Cpf }).IsUnique();

        builder.HasOne<Organization>()
            .WithMany()
            .HasForeignKey(p => p.OrganizationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(p => p.Assignments)
            .WithOne()
            .HasForeignKey(a => new { a.OrganizationId, a.PatientId })
            .HasPrincipalKey(p => new { p.OrganizationId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.Navigation(p => p.Assignments).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class PatientProfessionalAssignmentConfiguration : IEntityTypeConfiguration<PatientProfessionalAssignment>
{
    public void Configure(EntityTypeBuilder<PatientProfessionalAssignment> builder)
    {
        builder.ToTable("PatientProfessionalAssignments");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();

        builder.HasIndex(a => new { a.OrganizationId, a.PatientId, a.ProfessionalUserId }).IsUnique();
        builder.HasIndex(a => new { a.OrganizationId, a.ProfessionalUserId, a.IsActive });

        // O profissional é referenciado pela associação (OrganizationId, UserId): o banco impede
        // vincular paciente a alguém que não pertence à mesma organização.
        builder.HasOne<OrganizationMembership>()
            .WithMany()
            .HasForeignKey(a => new { a.OrganizationId, a.ProfessionalUserId })
            .HasPrincipalKey(m => new { m.OrganizationId, m.UserId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
