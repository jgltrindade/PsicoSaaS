using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PsicoSaaS.Domain.Entities;

namespace PsicoSaaS.Infrastructure.Persistence.Configurations;

internal sealed class SecurityEventConfiguration : IEntityTypeConfiguration<SecurityEvent>
{
    public void Configure(EntityTypeBuilder<SecurityEvent> builder)
    {
        builder.ToTable("SecurityEvents");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Id).ValueGeneratedNever();
        builder.Property(e => e.EventType).HasMaxLength(SecurityEvent.EventTypeMaxLength).IsRequired();
        builder.Property(e => e.Email).HasMaxLength(SecurityEvent.EmailMaxLength);
        builder.Property(e => e.IpAddress).HasMaxLength(SecurityEvent.IpAddressMaxLength);
        builder.Property(e => e.Details).HasMaxLength(SecurityEvent.DetailsMaxLength);

        builder.HasIndex(e => e.OccurredAtUtc);
        builder.HasIndex(e => new { e.OrganizationId, e.OccurredAtUtc });
        builder.HasIndex(e => new { e.UserId, e.OccurredAtUtc });

        builder.HasOne<Organization>()
            .WithMany()
            .HasForeignKey(e => e.OrganizationId)
            .IsRequired(false)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
