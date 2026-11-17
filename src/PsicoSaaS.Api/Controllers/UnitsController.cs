using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PsicoSaaS.Api.Auth;
using PsicoSaaS.Application.Organizations;

namespace PsicoSaaS.Api.Controllers;

/// <summary>Unidades de atendimento da organização ativa.</summary>
[ApiController]
[Route("api/units")]
[Produces("application/json")]
public sealed class UnitsController(IOrganizationUnitService unitService) : ControllerBase
{
    /// <summary>Unidades (por padrão, só ativas). Disponível a todos os membros (agenda).</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<OrganizationUnitDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<OrganizationUnitDto>>> List([FromQuery] bool includeInactive, CancellationToken cancellationToken) =>
        Ok(await unitService.ListAsync(includeInactive, cancellationToken));

    [HttpPost]
    [Authorize(Policy = Policies.OrganizationSettings)]
    [ProducesResponseType<OrganizationUnitDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<OrganizationUnitDto>> Create(SaveOrganizationUnitRequest request, CancellationToken cancellationToken) =>
        StatusCode(StatusCodes.Status201Created, await unitService.CreateAsync(request, cancellationToken));

    /// <summary>Edita ou desativa (unidades não são excluídas; consultas antigas mantêm a referência).</summary>
    [HttpPut("{id:guid}")]
    [Authorize(Policy = Policies.OrganizationSettings)]
    [ProducesResponseType<OrganizationUnitDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrganizationUnitDto>> Update(Guid id, SaveOrganizationUnitRequest request, CancellationToken cancellationToken) =>
        Ok(await unitService.UpdateAsync(id, request, cancellationToken));
}
