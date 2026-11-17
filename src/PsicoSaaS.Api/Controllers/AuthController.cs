using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PsicoSaaS.Api.Auth;
using PsicoSaaS.Application.Auth;

namespace PsicoSaaS.Api.Controllers;

[ApiController]
[Route("api/auth")]
[Produces("application/json")]
public sealed class AuthController(IAuthService authService, IPasswordResetService passwordResetService) : ControllerBase
{
    /// <summary>Cria usuário, organização (Individual ou Clinic) e associação do criador; inicia a sessão.</summary>
    [HttpPost("register-organization")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Registration)]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AuthResponse>> RegisterOrganization(RegisterOrganizationRequest request, CancellationToken cancellationToken)
    {
        var result = await authService.RegisterOrganizationAsync(request, cancellationToken);
        RefreshTokenCookie.Write(Response, result.RefreshToken, result.RefreshTokenExpiresAtUtc);
        return StatusCode(StatusCodes.Status201Created, result.Response);
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        var result = await authService.LoginAsync(request, HttpContext.Connection.RemoteIpAddress?.ToString(), cancellationToken);
        RefreshTokenCookie.Write(Response, result.RefreshToken, result.RefreshTokenExpiresAtUtc);
        return Ok(result.Response);
    }

    /// <summary>Renova o access token usando o refresh token do cookie HttpOnly (com rotação).</summary>
    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AuthResponse>> Refresh(CancellationToken cancellationToken)
    {
        var refreshToken = RefreshTokenCookie.Read(Request);
        if (refreshToken is null)
        {
            return SessionExpired();
        }

        try
        {
            var result = await authService.RefreshAsync(refreshToken, cancellationToken);
            RefreshTokenCookie.Write(Response, result.RefreshToken, result.RefreshTokenExpiresAtUtc);
            return Ok(result.Response);
        }
        catch (ConcurrentRefreshException ex)
        {
            // Outra requisição já rotacionou o token e o navegador recebeu o cookie novo: não apaga o cookie.
            var conflict = Problem(statusCode: StatusCodes.Status409Conflict, title: "Renovação em andamento", detail: ex.Message);
            ((ProblemDetails)conflict.Value!).Extensions["code"] = "auth.refresh-in-progress";
            return conflict;
        }
        catch (AuthenticationFailedException)
        {
            // Resposta montada aqui (e não pelo handler global, que limpa os cabeçalhos)
            // para que a remoção do cookie inválido chegue ao navegador.
            RefreshTokenCookie.Delete(Response);
            return SessionExpired();
        }
    }

    /// <summary>Revoga a sessão (cadeia de refresh tokens) e remove o cookie.</summary>
    [HttpPost("logout")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        await authService.LogoutAsync(RefreshTokenCookie.Read(Request), cancellationToken);
        RefreshTokenCookie.Delete(Response);
        return NoContent();
    }

    /// <summary>Usuário autenticado, organização ativa e organizações disponíveis.</summary>
    [HttpGet("me")]
    [ProducesResponseType<SessionResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<SessionResponse>> Me(CancellationToken cancellationToken) =>
        Ok(await authService.GetSessionAsync(cancellationToken));

    /// <summary>Sessões ativas do usuário (aparelhos/navegadores), com a atual marcada.</summary>
    [HttpGet("sessions")]
    [ProducesResponseType<IReadOnlyList<SessionDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<SessionDto>>> Sessions(CancellationToken cancellationToken) =>
        Ok(await authService.ListSessionsAsync(cancellationToken));

    /// <summary>Encerra uma sessão do próprio usuário (o access token dela deixa de valer na hora).</summary>
    [HttpDelete("sessions/{sessionId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RevokeSession(Guid sessionId, CancellationToken cancellationToken)
    {
        if (await authService.RevokeSessionAsync(sessionId, cancellationToken))
        {
            RefreshTokenCookie.Delete(Response);
        }

        return NoContent();
    }

    /// <summary>Encerra todas as sessões do usuário, exceto a atual.</summary>
    [HttpPost("sessions/revoke-others")]
    [ProducesResponseType<RevokedSessionsResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<RevokedSessionsResponse>> RevokeOtherSessions(CancellationToken cancellationToken) =>
        Ok(new RevokedSessionsResponse(await authService.RevokeOtherSessionsAsync(cancellationToken)));

    /// <summary>Troca a senha (exige a atual). Encerra todas as sessões e devolve uma sessão nova para este aparelho.</summary>
    [HttpPost("change-password")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AuthResponse>> ChangePassword(ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        var result = await authService.ChangePasswordAsync(request, cancellationToken);
        RefreshTokenCookie.Write(Response, result.RefreshToken, result.RefreshTokenExpiresAtUtc);
        return Ok(result.Response);
    }

    private ObjectResult SessionExpired() =>
        Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Não autenticado", detail: "Sessão expirada. Entre novamente.");

    /// <summary>
    /// Solicita a redefinição de senha. Responde sempre 202, exista ou não a conta (evita enumeração).
    /// Sem provedor de e-mail no MVP: em Development o link vai para a caixa de saída local (%LOCALAPPDATA%\PsicoSaaS\DevOutbox).
    /// </summary>
    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest request, CancellationToken cancellationToken)
    {
        await passwordResetService.RequestResetAsync(request, cancellationToken);
        return Accepted();
    }

    /// <summary>Define nova senha com o token do link; encerra todas as sessões abertas do usuário.</summary>
    [HttpPost("reset-password")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        await passwordResetService.ResetPasswordAsync(request, cancellationToken);
        return NoContent();
    }
}

public sealed record RevokedSessionsResponse(int Revoked);
