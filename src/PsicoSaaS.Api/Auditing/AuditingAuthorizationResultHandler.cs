using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Auditing;

namespace PsicoSaaS.Api.Auditing;

/// <summary>
/// Registra tentativas de acesso negadas pelas políticas de papel (403) antes de responder. Só método e
/// caminho (sem query string nem corpo) entram no evento.
/// </summary>
internal sealed class AuditingAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        if (authorizeResult.Forbidden)
        {
            var tenant = context.RequestServices.GetRequiredService<ITenantContext>().Current;
            await context.RequestServices.GetRequiredService<ISecurityEventRecorder>().RecordAsync(new SecurityEventEntry(
                SecurityEventTypes.AccessDenied,
                tenant?.UserId,
                tenant?.OrganizationId,
                Details: $"{context.Request.Method} {context.Request.Path} — papel sem permissão."));
        }

        await _default.HandleAsync(next, context, policy, authorizeResult);
    }
}
