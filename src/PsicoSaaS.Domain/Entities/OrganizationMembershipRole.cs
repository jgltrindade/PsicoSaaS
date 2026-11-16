using PsicoSaaS.Domain.Common;
using PsicoSaaS.Domain.Enums;

namespace PsicoSaaS.Domain.Entities;

/// <summary>Papel atribuído a uma associação. Chave composta (MembershipId, Role).</summary>
public class OrganizationMembershipRole : ITenantOwned
{
    private OrganizationMembershipRole()
    {
    }

    internal OrganizationMembershipRole(Guid organizationId, Guid membershipId, OrganizationRole role)
    {
        OrganizationId = organizationId;
        MembershipId = membershipId;
        Role = role;
    }

    public Guid OrganizationId { get; private set; }

    public Guid MembershipId { get; private set; }

    public OrganizationRole Role { get; private set; }
}
