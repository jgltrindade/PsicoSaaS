namespace PsicoSaaS.Api.Auth;

/// <summary>
/// Cookie HttpOnly do refresh token. <c>SameSite=Strict</c> + <c>Secure</c>; o Angular em
/// desenvolvimento acessa a API pela mesma origem (proxy do <c>ng serve</c>). O caminho
/// <c>/api</c> cobre refresh, logout e troca de organização.
/// </summary>
internal static class RefreshTokenCookie
{
    public const string Name = "psicosaas_rt";
    private const string CookiePath = "/api";

    public static string? Read(HttpRequest request) =>
        request.Cookies.TryGetValue(Name, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    public static void Write(HttpResponse response, string refreshToken, DateTime expiresAtUtc) =>
        response.Cookies.Append(Name, refreshToken, BuildOptions(new DateTimeOffset(expiresAtUtc, TimeSpan.Zero)));

    public static void Delete(HttpResponse response) =>
        response.Cookies.Delete(Name, BuildOptions(expires: null));

    private static CookieOptions BuildOptions(DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = CookiePath,
        IsEssential = true,
        Expires = expires,
    };
}
