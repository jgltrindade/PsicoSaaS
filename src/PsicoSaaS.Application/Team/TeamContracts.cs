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

/// <summary>
/// Convite simulado: não há envio de e-mail no protótipo. Se o e-mail ainda não tem conta, ela é
/// criada com a senha inicial informada; se já tem, a pessoa é associada à organização.
/// </summary>
public sealed class AddTeamMemberRequest
{
    [Required(ErrorMessage = "Informe o nome completo.")]
    [StringLength(200, MinimumLength = 3, ErrorMessage = "O nome deve ter entre {2} e {1} caracteres.")]
    public string FullName { get; init; } = string.Empty;

    [Required(ErrorMessage = "Informe o e-mail.")]
    [EmailAddress(ErrorMessage = "Informe um e-mail válido.")]
    [StringLength(256, ErrorMessage = "O e-mail deve ter no máximo {1} caracteres.")]
    public string Email { get; init; } = string.Empty;

    [Required(ErrorMessage = "Selecione ao menos um papel.")]
    [MinLength(1, ErrorMessage = "Selecione ao menos um papel.")]
    public IReadOnlyList<OrganizationRole> Roles { get; init; } = [];

    [StringLength(128, MinimumLength = 10, ErrorMessage = "A senha inicial deve ter entre {2} e {1} caracteres.")]
    public string? InitialPassword { get; init; }
}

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

    Task<TeamMemberDto> AddMemberAsync(AddTeamMemberRequest request, CancellationToken cancellationToken);

    Task<TeamMemberDto> UpdateRolesAsync(Guid membershipId, IReadOnlyList<OrganizationRole> roles, CancellationToken cancellationToken);

    Task<TeamMemberDto> SetActiveAsync(Guid membershipId, bool isActive, CancellationToken cancellationToken);
}
