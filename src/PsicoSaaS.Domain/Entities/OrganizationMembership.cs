using PsicoSaaS.Domain.Common;
using PsicoSaaS.Domain.Enums;

namespace PsicoSaaS.Domain.Entities;

/// <summary>
/// Associação de um usuário a uma organização. Um membro pode acumular papéis
/// (ex.: Owner + Psychologist em um consultório individual).
/// </summary>
public class OrganizationMembership : ITenantOwned
{
    private readonly List<OrganizationMembershipRole> _roles = [];

    private OrganizationMembership()
    {
    }

    public OrganizationMembership(Guid organizationId, Guid userId, IEnumerable<OrganizationRole> roles, DateTime createdAtUtc)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId é obrigatório.", nameof(organizationId));
        }

        if (userId == Guid.Empty)
        {
            throw new ArgumentException("UserId é obrigatório.", nameof(userId));
        }

        Id = Guid.CreateVersion7();
        OrganizationId = organizationId;
        UserId = userId;
        IsActive = true;
        CreatedAtUtc = createdAtUtc;

        foreach (var role in roles.Distinct())
        {
            _roles.Add(new OrganizationMembershipRole(organizationId, Id, role));
        }

        if (_roles.Count == 0)
        {
            throw new ArgumentException("A associação precisa de ao menos um papel.", nameof(roles));
        }
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid UserId { get; private set; }

    public bool IsActive { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public Organization? Organization { get; private set; }

    public IReadOnlyCollection<OrganizationMembershipRole> Roles => _roles.AsReadOnly();

    public bool HasRole(OrganizationRole role) => _roles.Exists(r => r.Role == role);

    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;
}
