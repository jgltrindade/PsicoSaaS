using System.Security.Claims;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Infrastructure.Auth;

namespace PsicoSaaS.Api.Auth;

/// <summary>Dados do cliente a partir da requisição HTTP atual.</summary>
internal sealed class HttpClientContext(IHttpContextAccessor accessor) : IClientContext
{
    public string? IpAddress => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    public string? UserAgent =>
        accessor.HttpContext?.Request.Headers.UserAgent.ToString() is { Length: > 0 } userAgent ? userAgent : null;

    public Guid? SessionId =>
        Guid.TryParse(accessor.HttpContext?.User.FindFirstValue(AppClaimTypes.SessionId), out var sessionId) ? sessionId : null;
}
