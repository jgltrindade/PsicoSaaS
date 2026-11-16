using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using PsicoSaaS.Application.Auth;
using PsicoSaaS.Domain.Enums;

namespace PsicoSaaS.Tests.Integration.Infrastructure;

/// <summary>Sessão de teste: access token + valor do cookie de refresh, controlados explicitamente.</summary>
public sealed record TestSession(string AccessToken, string? RefreshCookie, SessionResponse Session);

/// <summary>Helpers HTTP para os testes de integração (cookies geridos manualmente).</summary>
public static class ApiTestClient
{
    public const string TestPassword = "SenhaTeste2026";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static string UniqueEmail(string prefix) => $"{prefix}.{Guid.NewGuid():N}@demo.psicosaas.test";

    public static async Task<TestSession> RegisterAsync(
        HttpClient client,
        OrganizationType type = OrganizationType.Individual,
        bool ownerIsPsychologist = true,
        string? email = null)
    {
        var response = await client.PostAsJsonAsync("/api/auth/register-organization", new
        {
            organizationName = $"Organização Teste {Guid.NewGuid():N}"[..30],
            organizationType = type.ToString(),
            fullName = "Pessoa de Teste",
            email = email ?? UniqueEmail("owner"),
            password = TestPassword,
            ownerIsPsychologist,
        }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadSessionAsync(response);
    }

    public static async Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password = TestPassword) =>
        await client.PostAsJsonAsync("/api/auth/login", new { email, password }, TestContext.Current.CancellationToken);

    public static async Task<TestSession> ReadSessionAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<AuthResponse>(Json, TestContext.Current.CancellationToken);
        Assert.NotNull(body);
        return new TestSession(body.AccessToken, ExtractRefreshCookie(response), body.Session);
    }

    public static string? ExtractRefreshCookie(HttpResponseMessage response) =>
        GetRefreshSetCookie(response)?.Split(';', 2)[0].Split('=', 2)[1] is { Length: > 0 } value ? value : null;

    public static string? GetRefreshSetCookie(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.FirstOrDefault(v => v.StartsWith("psicosaas_rt=", StringComparison.Ordinal))
            : null;

    public static HttpRequestMessage Request(HttpMethod method, string url, string? accessToken = null, string? refreshCookie = null, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        if (refreshCookie is not null)
        {
            request.Headers.Add("Cookie", $"psicosaas_rt={refreshCookie}");
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: Json);
        }

        return request;
    }

    public static Task<HttpResponseMessage> SendAsync(this HttpClient client, HttpMethod method, string url, string? accessToken = null, string? refreshCookie = null, object? body = null) =>
        client.SendAsync(Request(method, url, accessToken, refreshCookie, body), TestContext.Current.CancellationToken);
}
