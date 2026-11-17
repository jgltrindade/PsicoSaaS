using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PsicoSaaS.Api.Auth;
using PsicoSaaS.Application.Auditing;
using PsicoSaaS.Application.Common;

namespace PsicoSaaS.Api.Controllers;

/// <summary>Trilha de auditoria (Owner/ClinicAdmin, só das organizações que a pessoa administra).</summary>
[ApiController]
[Route("api/audit")]
[Produces("application/json")]
[Authorize(Policy = Policies.AuditView)]
public sealed class AuditController(IAuditQueryService auditQueries) : ControllerBase
{
    [HttpGet("events")]
    [ProducesResponseType<PagedResult<AuditEventDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<AuditEventDto>>> Events([FromQuery] AuditEventQuery query, CancellationToken cancellationToken) =>
        Ok(await auditQueries.ListAsync(query, cancellationToken));

    /// <summary>Opções dos filtros: organizações administradas, usuários e tipos de evento.</summary>
    [HttpGet("filters")]
    [ProducesResponseType<AuditFiltersDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<AuditFiltersDto>> Filters(CancellationToken cancellationToken) =>
        Ok(await auditQueries.GetFiltersAsync(cancellationToken));
}
