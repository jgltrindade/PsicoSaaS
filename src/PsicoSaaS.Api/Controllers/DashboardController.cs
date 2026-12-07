using Microsoft.AspNetCore.Mvc;
using PsicoSaaS.Application.Dashboard;

namespace PsicoSaaS.Api.Controllers;

/// <summary>Página inicial: resumo recortado pelos papéis do usuário.</summary>
[ApiController]
[Route("api/dashboard")]
[Produces("application/json")]
public sealed class DashboardController(IDashboardService dashboardService) : ControllerBase
{
    [HttpGet("summary")]
    [ProducesResponseType<DashboardSummaryDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<DashboardSummaryDto>> Summary(CancellationToken cancellationToken) =>
        Ok(await dashboardService.GetSummaryAsync(cancellationToken));

    /// <summary>Consultas de um dia (padrão: hoje) e a contagem dos 7 dias a partir de <paramref name="weekStart"/>.</summary>
    [HttpGet("day")]
    [ProducesResponseType<DashboardDayDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<DashboardDayDto>> Day(
        [FromQuery(Name = "date")] DateOnly? day,
        [FromQuery] DateOnly? weekStart,
        CancellationToken cancellationToken) =>
        Ok(await dashboardService.GetDayAsync(day, weekStart, cancellationToken));
}
