namespace PsicoSaaS.Api.Middleware;

/// <summary>
/// Cabeçalhos de segurança em <b>todas</b> as respostas da API (inclusive erros, 401/403 e páginas de
/// status), aplicados em <c>OnStarting</c> para não depender de qual componente gerou a resposta.
/// A API só devolve JSON e arquivos de áudio: a CSP bloqueia tudo (nada deve ser interpretado como
/// página). O Swagger UI (apenas em Development) recebe uma CSP própria, ainda sem permitir frames.
/// </summary>
internal static class SecurityHeaders
{
    public const string ApiContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";

    public const string SwaggerContentSecurityPolicy =
        "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; " +
        "connect-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'; object-src 'none'";

    public const string PermissionsPolicy = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            var isSwagger = context.Request.Path.StartsWithSegments("/swagger") || context.Request.Path.StartsWithSegments("/openapi");

            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers.ContentSecurityPolicy = isSwagger ? SwaggerContentSecurityPolicy : ApiContentSecurityPolicy;
            headers["Referrer-Policy"] = "no-referrer";
            headers["Permissions-Policy"] = PermissionsPolicy;
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            headers["Cross-Origin-Resource-Policy"] = "same-origin";
            headers.Remove("Server");
            headers.Remove("X-Powered-By");

            // Respostas da API podem conter dados pessoais/clínicos: nunca em cache de navegador ou proxy.
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                headers.CacheControl = "no-store";
                headers.Pragma = "no-cache";
            }

            return Task.CompletedTask;
        });

        await next();
    });
}
