using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using PsicoSaaS.Api.Auditing;
using PsicoSaaS.Application.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using PsicoSaaS.Api.Auth;
using PsicoSaaS.Infrastructure.Auth;
using PsicoSaaS.Infrastructure.Tenancy;

namespace PsicoSaaS.Api.Extensions;

internal static class AuthenticationExtensions
{
    public static IServiceCollection AddApiAuthentication(this IServiceCollection services)
    {
        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer();

        // Configurado via IOptions para usar a chave já validada de JwtOptions.
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwtOptions) =>
            {
                var jwt = jwtOptions.Value;
                bearer.MapInboundClaims = false;
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(jwt.GetSigningKeyBytes()),
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    NameClaimType = AppClaimTypes.Name,
                    RoleClaimType = AppClaimTypes.Role,
                };
                bearer.Events = new JwtBearerEvents { OnTokenValidated = ResolveTenantAsync };
            });

        services.AddHttpContextAccessor();
        services.AddScoped<IClientContext, HttpClientContext>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, AuditingAuthorizationResultHandler>();

        // Por padrão, todo endpoint exige usuário autenticado; exceções usam [AllowAnonymous].
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .Build())
            .AddApiPolicies();

        return services;
    }

    /// <summary>
    /// Após validar assinatura e validade do JWT, confirma no banco que a sessão e a associação do
    /// token continuam ativas e carrega os papéis atuais. Sessão encerrada ou associação revogada: 401.
    /// </summary>
    private static async Task ResolveTenantAsync(TokenValidatedContext context)
    {
        var principal = context.Principal;
        if (principal?.Identity is not ClaimsIdentity identity
            || !Guid.TryParse(principal.FindFirstValue(AppClaimTypes.Subject), out var userId)
            || !Guid.TryParse(principal.FindFirstValue(AppClaimTypes.OrganizationId), out var organizationId)
            || !Guid.TryParse(principal.FindFirstValue(AppClaimTypes.MembershipId), out var membershipId)
            || !Guid.TryParse(principal.FindFirstValue(AppClaimTypes.SessionId), out var sessionId))
        {
            context.Fail("Token sem identificação de organização ou de sessão.");
            return;
        }

        var services = context.HttpContext.RequestServices;
        var resolver = services.GetRequiredService<TenantResolver>();
        var tenant = await resolver.ResolveAsync(userId, organizationId, membershipId, sessionId, context.HttpContext.RequestAborted);
        if (tenant is null)
        {
            context.Fail("Sessão encerrada ou associação inválida/inativa.");
            return;
        }

        services.GetRequiredService<TenantContext>().Set(tenant);
        foreach (var role in tenant.Roles)
        {
            identity.AddClaim(new Claim(AppClaimTypes.Role, role.ToString()));
        }
    }
}
