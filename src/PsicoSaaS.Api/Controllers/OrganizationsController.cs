using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PsicoSaaS.Api.Auth;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Auth;
using PsicoSaaS.Application.WhatsApp;

namespace PsicoSaaS.Api.Controllers;

[ApiController]
[Route("api/organizations")]
[Produces("application/json")]
public sealed class OrganizationsController(
    IAuthService authService,
    ITenantContext tenantContext,
    IOrganizationSettingsService settingsService) : ControllerBase
{
    /// <summary>Dados da organização ativa, instruções de pagamento e modo de WhatsApp em uso.</summary>
    [HttpGet("current/settings")]
    [ProducesResponseType<OrganizationSettingsDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<OrganizationSettingsDto>> GetSettings(CancellationToken cancellationToken) =>
        Ok(await settingsService.GetAsync(cancellationToken));

    [HttpPut("current/settings")]
    [Authorize(Policy = Policies.OrganizationSettings)]
    [ProducesResponseType<OrganizationSettingsDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<OrganizationSettingsDto>> UpdateSettings(UpdateOrganizationSettingsRequest request, CancellationToken cancellationToken) =>
        Ok(await settingsService.UpdateAsync(request, cancellationToken));

    /// <summary>Organizações em que o usuário autenticado possui associação ativa.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<OrganizationSummaryDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<OrganizationSummaryDto>>> List(CancellationToken cancellationToken) =>
        Ok(await authService.GetOrganizationsAsync(cancellationToken));

    /// <summary>Organização ativa da sessão.</summary>
    [HttpGet("current")]
    [ProducesResponseType<OrganizationSummaryDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<OrganizationSummaryDto>> Current(CancellationToken cancellationToken)
    {
        var organizations = await authService.GetOrganizationsAsync(cancellationToken);
        var current = organizations.Single(o => o.Id == tenantContext.Required.OrganizationId);
        return Ok(current);
    }

    /// <summary>
    /// Troca a organização ativa. A associação é validada no backend e uma nova sessão
    /// (access + refresh token) é emitida para o contexto selecionado.
    /// </summary>
    [HttpPost("switch")]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AuthResponse>> Switch(SwitchOrganizationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var result = await authService.SwitchOrganizationAsync(request.OrganizationId!.Value, RefreshTokenCookie.Read(Request), cancellationToken);
        RefreshTokenCookie.Write(Response, result.RefreshToken, result.RefreshTokenExpiresAtUtc);
        return Ok(result.Response);
    }
}
