using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PsicoSaaS.Domain.Entities;

namespace PsicoSaaS.Infrastructure.Persistence.Configurations;

internal sealed class AppointmentConfiguration : IEntityTypeConfiguration<Appointment>
{
    public void Configure(EntityTypeBuilder<Appointment> builder)
    {
        builder.ToTable("Appointments");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();

        // Permite FK composta (OrganizationId, AppointmentId) a partir de cobranças e registros clínicos.
        builder.HasAlternateKey(a => new { a.OrganizationId, a.Id });

        builder.Property(a => a.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(a => a.Modality).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(a => a.AdministrativeNotes).HasMaxLength(Appointment.AdministrativeNotesMaxLength);
        builder.Property(a => a.CancellationReason).HasMaxLength(Appointment.CancellationReasonMaxLength);

        builder.HasIndex(a => new { a.OrganizationId, a.ProfessionalUserId, a.StartsAtUtc });
        builder.HasIndex(a => new { a.OrganizationId, a.StartsAtUtc });
        builder.HasIndex(a => new { a.OrganizationId, a.PatientId, a.StartsAtUtc });

        // Paciente e profissional obrigatoriamente da mesma organização da consulta (FKs compostas).
        builder.HasOne<Patient>()
            .WithMany()
            .HasForeignKey(a => new { a.OrganizationId, a.PatientId })
            .HasPrincipalKey(p => new { p.OrganizationId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<OrganizationUnit>()
            .WithMany()
            .HasForeignKey(a => new { a.OrganizationId, a.UnitId })
            .HasPrincipalKey(u => new { u.OrganizationId, u.Id })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<OrganizationMembership>()
            .WithMany()
            .HasForeignKey(a => new { a.OrganizationId, a.ProfessionalUserId })
            .HasPrincipalKey(m => new { m.OrganizationId, m.UserId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
