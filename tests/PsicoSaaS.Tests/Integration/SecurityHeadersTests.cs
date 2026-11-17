using System.Net;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;
using static PsicoSaaS.Tests.Integration.Infrastructure.ClinicScenario;

namespace PsicoSaaS.Tests.Integration;

/// <summary>Achado M3: cabeçalhos de segurança em todas as respostas da API, inclusive erros.</summary>
[Collection(MySqlTestGroup.Name)]
public sealed class SecurityHeadersTests(PsicoSaaSApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateApiClient();

    private static void AssertSecurityHeaders(HttpResponseMessage response)
    {
        string Header(string name) =>
            response.Headers.TryGetValues(name, out var values) ? string.Join(", ", values)
            : response.Content.Headers.TryGetValues(name, out var contentValues) ? string.Join(", ", contentValues)
            : string.Empty;

        Assert.Equal("nosniff", Header("X-Content-Type-Options"));
        Assert.Equal("DENY", Header("X-Frame-Options"));
        Assert.Equal("default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'", Header("Content-Security-Policy"));
        Assert.Equal("no-referrer", Header("Referrer-Policy"));
        Assert.Contains("camera=()", Header("Permissions-Policy"), StringComparison.Ordinal);
        Assert.Equal("same-origin", Header("Cross-Origin-Opener-Policy"));
        Assert.Equal("same-origin", Header("Cross-Origin-Resource-Policy"));
        Assert.Contains("no-store", Header("Cache-Control"), StringComparison.Ordinal);
        Assert.Empty(Header("Server"));
        Assert.Empty(Header("X-Powered-By"));
    }

    [MySqlFact]
    public async Task Successful_and_anonymous_responses_carry_security_headers()
    {
        var health = await _client.GetAsync(new Uri("/api/health", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        AssertSecurityHeaders(health);

        var session = await RegisterAsync(_client);
        var me = await _client.SendAsync(HttpMethod.Get, "/api/auth/me", session.AccessToken);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        AssertSecurityHeaders(me);
    }

    [MySqlFact]
    public async Task Error_responses_carry_security_headers_too()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);

        var unauthorized = await _client.SendAsync(HttpMethod.Get, "/api/patients");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        AssertSecurityHeaders(unauthorized);

        var forbidden = await _client.SendAsync(HttpMethod.Get, "/api/charges", clinic.Receptionist.AccessToken);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        AssertSecurityHeaders(forbidden);

        var notFound = await _client.SendAsync(HttpMethod.Get, $"/api/patients/{Guid.NewGuid()}", clinic.Receptionist.AccessToken);
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
        AssertSecurityHeaders(notFound);

        var invalid = await _client.SendAsync(HttpMethod.Post, "/api/auth/login", body: new { email = "não-é-email", password = "" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        AssertSecurityHeaders(invalid);
    }
}
