using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PsicoSaaS.Domain.Entities;

namespace PsicoSaaS.Infrastructure.Persistence.Configurations;

internal sealed class WhatsAppMessageConfiguration : IEntityTypeConfiguration<WhatsAppMessage>
{
    public void Configure(EntityTypeBuilder<WhatsAppMessage> builder)
    {
        builder.ToTable("WhatsAppMessages");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.ToPhone).HasMaxLength(WhatsAppMessage.PhoneMaxLength).IsRequired();
        builder.Property(m => m.Body).HasMaxLength(WhatsAppMessage.BodyMaxLength).IsRequired();
        builder.Property(m => m.ProviderMessageId).HasMaxLength(WhatsAppMessage.ProviderMessageIdMaxLength);
        builder.Property(m => m.Error).HasMaxLength(WhatsAppMessage.ErrorMaxLength);
        builder.Property(m => m.Provider).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(m => m.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(m => m.Kind).HasConversion<string>().HasMaxLength(30).IsRequired();

        builder.HasIndex(m => new { m.OrganizationId, m.CreatedAtUtc });
        builder.HasIndex(m => new { m.OrganizationId, m.ChargeId });

        builder.HasOne<Patient>()
            .WithMany()
            .HasForeignKey(m => new { m.OrganizationId, m.PatientId })
            .HasPrincipalKey(p => new { p.OrganizationId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<Charge>()
            .WithMany()
            .HasForeignKey(m => new { m.OrganizationId, m.ChargeId })
            .HasPrincipalKey(c => new { c.OrganizationId, c.Id })
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
