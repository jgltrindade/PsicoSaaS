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
}
