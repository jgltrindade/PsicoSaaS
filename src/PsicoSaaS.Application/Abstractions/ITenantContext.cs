using PsicoSaaS.Domain.Enums;

namespace PsicoSaaS.Application.Abstractions;

/// <summary>
/// Organização ativa da requisição, resolvida no backend a partir da identidade autenticada
/// e de uma associação válida. Nunca é preenchida a partir de dados enviados pelo frontend.
/// </summary>
public interface ITenantContext
{
    /// <summary>Tenant atual ou <c>null</c> quando não há organização resolvida.</summary>
    TenantInfo? Current { get; }

    /// <summary>Tenant atual; lança exceção quando não há organização resolvida.</summary>
    TenantInfo Required { get; }
}

public sealed record TenantInfo(
    Guid OrganizationId,
    Guid UserId,
    Guid MembershipId,
    IReadOnlySet<OrganizationRole> Roles)
{
    public bool IsInRole(OrganizationRole role) => Roles.Contains(role);

    public bool IsInAnyRole(params OrganizationRole[] roles) => roles.Any(Roles.Contains);
}
