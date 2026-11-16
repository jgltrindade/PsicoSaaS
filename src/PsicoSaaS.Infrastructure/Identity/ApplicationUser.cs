using Microsoft.AspNetCore.Identity;

namespace PsicoSaaS.Infrastructure.Identity;

/// <summary>
/// Usuário global (ASP.NET Core Identity). O acesso a cada organização e os papéis ficam em
/// <see cref="Domain.Entities.OrganizationMembership"/>.
/// </summary>
public class ApplicationUser : IdentityUser<Guid>
{
    public const int FullNameMaxLength = 200;

    public string FullName { get; set; } = string.Empty;

    public DateTime CreatedAtUtc { get; set; }
}
