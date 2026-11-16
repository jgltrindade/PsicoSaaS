using System.Threading.RateLimiting;

namespace PsicoSaaS.Api.Auth;

internal static class RateLimitPolicies
{
    public const string Auth = "auth";

    /// <summary>
    /// Limite por IP para login, cadastro e refresh (mitiga força bruta). Configurável em
    /// <c>RateLimiting:AuthPermitLimit</c> / <c>RateLimiting:AuthWindowSeconds</c>.
    /// </summary>
    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var permitLimit = configuration.GetValue("RateLimiting:AuthPermitLimit", 20);
        var window = TimeSpan.FromSeconds(configuration.GetValue("RateLimiting:AuthWindowSeconds", 60));

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(Auth, httpContext => RateLimitPartition.GetFixedWindowLimiter(
                httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = permitLimit,
                    Window = window,
                    QueueLimit = 0,
                }));
        });

        return services;
    }
}
