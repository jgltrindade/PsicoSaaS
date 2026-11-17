using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PsicoSaaS.Api.Auth;
using PsicoSaaS.Application.Auth;
using PsicoSaaS.Application.Team;

namespace PsicoSaaS.Api.Controllers;

/// <summary>
/// Aceite de convites (anônimo, protegido pelo token do link). O token vai no corpo da requisição,
/// nunca na URL da API, para não aparecer em logs de acesso.
/// </summary>
[ApiController]
[Route("api/invitations")]
[Produces("application/json")]
[AllowAnonymous]
[EnableRateLimiting(RateLimitPolicies.Auth)]
public sealed class InvitationsController(IInvitationAcceptanceService invitations, IAuthService authService) : ControllerBase
{
    [HttpPost("preview")]
    [ProducesResponseType<InvitationPreviewDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<InvitationPreviewDto>> Preview(InvitationTokenRequest request, CancellationToken cancellationToken) =>
        Ok(await invitations.PreviewAsync(request.Token, cancellationToken));

    /// <summary>Aceita o convite e inicia a sessão na organização (encerra a sessão anterior deste navegador, se houver).</summary>
    [HttpPost("accept")]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AuthResponse>> Accept(AcceptInvitationRequest request, CancellationToken cancellationToken)
    {
        var result = await invitations.AcceptAsync(request, HttpContext.Connection.RemoteIpAddress?.ToString(), cancellationToken);
        await authService.LogoutAsync(RefreshTokenCookie.Read(Request), cancellationToken);
        RefreshTokenCookie.Write(Response, result.RefreshToken, result.RefreshTokenExpiresAtUtc);
        return Ok(result.Response);
    }
}
