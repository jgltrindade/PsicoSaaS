using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PsicoSaaS.Api.Auth;
using PsicoSaaS.Application.Patients;
using PsicoSaaS.Application.Team;

namespace PsicoSaaS.Api.Controllers;

[ApiController]
[Route("api/team")]
[Produces("application/json")]
public sealed class TeamController(ITeamService teamService) : ControllerBase
{
    [HttpGet("members")]
    [Authorize(Policy = Policies.TeamManage)]
    [ProducesResponseType<IReadOnlyList<TeamMemberDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IReadOnlyList<TeamMemberDto>>> Members(CancellationToken cancellationToken) =>
        Ok(await teamService.ListMembersAsync(cancellationToken));

    /// <summary>Convite simulado: cria a conta (com senha inicial) ou associa uma conta existente.</summary>
    [HttpPost("members")]
    [Authorize(Policy = Policies.TeamManage)]
    [ProducesResponseType<TeamMemberDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<TeamMemberDto>> Add(AddTeamMemberRequest request, CancellationToken cancellationToken)
    {
        var member = await teamService.AddMemberAsync(request, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, member);
    }

    [HttpPut("members/{membershipId:guid}/roles")]
    [Authorize(Policy = Policies.TeamManage)]
    [ProducesResponseType<TeamMemberDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<TeamMemberDto>> UpdateRoles(Guid membershipId, UpdateMemberRolesRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Ok(await teamService.UpdateRolesAsync(membershipId, request.Roles, cancellationToken));
    }

    [HttpPost("members/{membershipId:guid}/deactivate")]
    [Authorize(Policy = Policies.TeamManage)]
    [ProducesResponseType<TeamMemberDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<TeamMemberDto>> Deactivate(Guid membershipId, CancellationToken cancellationToken) =>
        Ok(await teamService.SetActiveAsync(membershipId, isActive: false, cancellationToken));

    [HttpPost("members/{membershipId:guid}/activate")]
    [Authorize(Policy = Policies.TeamManage)]
    [ProducesResponseType<TeamMemberDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<TeamMemberDto>> Activate(Guid membershipId, CancellationToken cancellationToken) =>
        Ok(await teamService.SetActiveAsync(membershipId, isActive: true, cancellationToken));

    /// <summary>Psicólogos ativos (para vínculos e agenda). Disponível a todos os membros.</summary>
    [HttpGet("professionals")]
    [ProducesResponseType<IReadOnlyList<ProfessionalDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ProfessionalDto>>> Professionals(CancellationToken cancellationToken) =>
        Ok(await teamService.ListProfessionalsAsync(cancellationToken));
}
