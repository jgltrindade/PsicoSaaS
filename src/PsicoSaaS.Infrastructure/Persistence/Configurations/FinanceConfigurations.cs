using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Domain.Entities;

namespace PsicoSaaS.Infrastructure.Persistence.Configurations;

internal sealed class ChargeConfiguration : IEntityTypeConfiguration<Charge>
{
    /// <summary>Índice único que impede duas cobranças ativas para a mesma consulta (regra RN-11).</summary>
    public const string ActiveChargeIndex = UniqueConstraints.ActiveChargePerAppointment;

    public void Configure(EntityTypeBuilder<Charge> builder)
    {
        builder.ToTable("Charges");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.HasAlternateKey(c => new { c.OrganizationId, c.Id });

        builder.Property(c => c.Description).HasMaxLength(Charge.DescriptionMaxLength).IsRequired();
        builder.Property(c => c.StatusReason).HasMaxLength(Charge.ReasonMaxLength);
        builder.Property(c => c.Status).HasConversion<string>().HasMaxLength(20).IsRequired();

        // Concorrência otimista: dois pagamentos simultâneos não podem ultrapassar o saldo.
        builder.Property(c => c.PaidAmount).IsConcurrencyToken();
        builder.Property(c => c.Status).IsConcurrencyToken();

        builder.Ignore(c => c.Balance);
        builder.Ignore(c => c.IsOpen);
        builder.Ignore(c => c.HasActivePayments);

        // MySQL não tem índice parcial: a coluna gerada (virtual e indexada) guarda o AppointmentId só enquanto a cobrança
        // conta como ativa (não cancelada) e fica NULL depois — o índice único aceita vários NULL.
        // Assim a garantia vale também contra requisições concorrentes e gravações fora da aplicação.
        builder.Property<Guid?>("ActiveAppointmentId")
            .HasColumnType("char(36)")
            .HasComputedColumnSql("(case when `Status` <> 'Cancelled' then `AppointmentId` else NULL end)", stored: true);
        builder.HasIndex("OrganizationId", "ActiveAppointmentId").IsUnique().HasDatabaseName(ActiveChargeIndex);

        builder.HasIndex(c => new { c.OrganizationId, c.Status, c.DueDate });
        builder.HasIndex(c => new { c.OrganizationId, c.PatientId });
        builder.HasIndex(c => new { c.OrganizationId, c.AppointmentId });

        builder.HasOne<Appointment>()
            .WithMany()
            .HasForeignKey(c => new { c.OrganizationId, c.AppointmentId })
            .HasPrincipalKey(a => new { a.OrganizationId, a.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Patient>()
            .WithMany()
            .HasForeignKey(c => new { c.OrganizationId, c.PatientId })
            .HasPrincipalKey(p => new { p.OrganizationId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(c => c.Payments)
            .WithOne()
            .HasForeignKey(p => new { p.OrganizationId, p.ChargeId })
            .HasPrincipalKey(c => new { c.OrganizationId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.Navigation(c => c.Payments).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ToTable("Payments");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Method).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(p => p.Notes).HasMaxLength(Payment.NotesMaxLength);

        builder.HasIndex(p => new { p.OrganizationId, p.PaidOn });

        builder.HasOne<OrganizationMembership>()
            .WithMany()
            .HasForeignKey(p => new { p.OrganizationId, p.RecordedByUserId })
            .HasPrincipalKey(m => new { m.OrganizationId, m.UserId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
