using System.ComponentModel.DataAnnotations;
using PsicoSaaS.Application.Patients;
using PsicoSaaS.Domain.Enums;

namespace PsicoSaaS.Application.Team;

public sealed record TeamMemberDto(
    Guid MembershipId,
    Guid UserId,
    string FullName,
    string Email,
    IReadOnlyList<OrganizationRole> Roles,
    bool IsActive,
    bool IsCurrentUser);

public sealed class UpdateMemberRolesRequest
{
    [Required(ErrorMessage = "Selecione ao menos um papel.")]
    [MinLength(1, ErrorMessage = "Selecione ao menos um papel.")]
    public IReadOnlyList<OrganizationRole> Roles { get; init; } = [];
}

public interface ITeamService
{
    Task<IReadOnlyList<TeamMemberDto>> ListMembersAsync(CancellationToken cancellationToken);

    /// <summary>Psicólogos ativos da organização (para vínculos e agenda).</summary>
    Task<IReadOnlyList<ProfessionalDto>> ListProfessionalsAsync(CancellationToken cancellationToken);

    /// <summary>Convida por e-mail; a pessoa só entra na organização ao aceitar (resposta idêntica para contas novas e existentes).</summary>
    Task<InvitationDto> InviteAsync(CreateInvitationRequest request, CancellationToken cancellationToken);

    /// <summary>Convites pendentes e expirados (aceitos e cancelados não aparecem).</summary>
    Task<IReadOnlyList<InvitationDto>> ListInvitationsAsync(CancellationToken cancellationToken);

    Task<InvitationDto> RevokeInvitationAsync(Guid invitationId, CancellationToken cancellationToken);

    Task<TeamMemberDto> UpdateRolesAsync(Guid membershipId, IReadOnlyList<OrganizationRole> roles, CancellationToken cancellationToken);

    Task<TeamMemberDto> SetActiveAsync(Guid membershipId, bool isActive, CancellationToken cancellationToken);
}
