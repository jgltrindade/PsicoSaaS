using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Infrastructure.Identity;

namespace PsicoSaaS.Infrastructure.Persistence.Configurations;

internal sealed class OrganizationInvitationConfiguration : IEntityTypeConfiguration<OrganizationInvitation>
{
    public void Configure(EntityTypeBuilder<OrganizationInvitation> builder)
    {
        builder.ToTable("OrganizationInvitations");
        builder.HasKey(i => i.Id);
        builder.Property(i => i.Id).ValueGeneratedNever();

        builder.Property(i => i.Email).HasMaxLength(OrganizationInvitation.EmailMaxLength).IsRequired();
        builder.Property(i => i.FullName).HasMaxLength(OrganizationInvitation.FullNameMaxLength).IsRequired();
        builder.Property(i => i.TokenHash).HasMaxLength(OrganizationInvitation.TokenHashLength).IsFixedLength().IsRequired();

        // Papéis como texto ("ClinicAdmin,Psychologist"): o convite é imutável, não precisa de tabela própria.
        builder.Property(i => i.Roles)
            .HasConversion(
                roles => string.Join(',', roles.Select(r => r.ToString())),
                text => text.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Enum.Parse<OrganizationRole>).ToList(),
                new ValueComparer<IReadOnlyList<OrganizationRole>>(
                    (a, b) => a!.SequenceEqual(b!),
                    roles => roles.Aggregate(0, (hash, role) => HashCode.Combine(hash, role)),
                    roles => roles.ToList()))
            .HasMaxLength(200)
            .IsRequired();

        // Aceite e cancelamento concorrentes: só um vence (o outro recebe 409).
        builder.Property(i => i.AcceptedAtUtc).IsConcurrencyToken();
        builder.Property(i => i.RevokedAtUtc).IsConcurrencyToken();

        builder.HasIndex(i => i.TokenHash).IsUnique();
        builder.HasIndex(i => new { i.OrganizationId, i.Email });

        builder.HasOne<Organization>()
            .WithMany()
            .HasForeignKey(i => i.OrganizationId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(i => i.CreatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
