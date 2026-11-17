using System.Threading.RateLimiting;

namespace PsicoSaaS.Api.Auth;

internal static class RateLimitPolicies
{
    public const string Auth = "auth";

    /// <summary>Cadastro de organização: limite mais baixo (dificulta testar e-mails em massa pelo cadastro).</summary>
    public const string Registration = "registration";

    /// <summary>
    /// Limite por IP para login, cadastro e refresh (mitiga força bruta). Configurável em
    /// <c>RateLimiting:AuthPermitLimit</c> / <c>RateLimiting:AuthWindowSeconds</c>.
    /// </summary>
    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services, IConfiguration configuration)
    {
        var permitLimit = configuration.GetValue("RateLimiting:AuthPermitLimit", 20);
        var window = TimeSpan.FromSeconds(configuration.GetValue("RateLimiting:AuthWindowSeconds", 60));
        var registrationLimit = configuration.GetValue("RateLimiting:RegistrationPermitLimit", 5);
        var registrationWindow = TimeSpan.FromSeconds(configuration.GetValue("RateLimiting:RegistrationWindowSeconds", 600));

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(Registration, httpContext => RateLimitPartition.GetFixedWindowLimiter(
                httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = registrationLimit,
                    Window = registrationWindow,
                    QueueLimit = 0,
                }));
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
