using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using PsicoSaaS.Application.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Infrastructure.Auth;
using PsicoSaaS.Infrastructure.Persistence;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;

namespace PsicoSaaS.Tests.Integration;

[Collection(MySqlTestGroup.Name)]
public sealed class AuthFlowTests(PsicoSaaSApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateApiClient();

    [MySqlFact]
    public async Task Register_individual_organization_creates_owner_psychologist_and_secure_refresh_cookie()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/register-organization", new
        {
            organizationName = "Consultório Teste",
            organizationType = "Individual",
            fullName = "Psicóloga Teste",
            email = UniqueEmail("individual"),
            password = TestPassword,
            ownerIsPsychologist = false,
        }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var session = await ReadSessionAsync(response);
        Assert.Equal(OrganizationType.Individual, session.Session.ActiveOrganization.Type);
        Assert.Equal([OrganizationRole.Owner, OrganizationRole.Psychologist], session.Session.ActiveOrganization.Roles);

        var cookie = GetRefreshSetCookie(response);
        Assert.NotNull(cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [MySqlFact]
    public async Task Register_clinic_without_psychologist_flag_grants_only_owner()
    {
        var session = await RegisterAsync(_client, OrganizationType.Clinic, ownerIsPsychologist: false);

        Assert.Equal([OrganizationRole.Owner], session.Session.ActiveOrganization.Roles);
    }

    [MySqlFact]
    public async Task Register_with_existing_email_is_rejected()
    {
        var email = UniqueEmail("duplicado");
        await RegisterAsync(_client, email: email);

        var response = await _client.PostAsJsonAsync("/api/auth/register-organization", new
        {
            organizationName = "Outra organização",
            organizationType = "Clinic",
            fullName = "Outra Pessoa",
            email,
            password = TestPassword,
        }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(TestContext.Current.CancellationToken);
        Assert.Equal("Não foi possível usar este e-mail. Se você já tem conta, entre ou use \"Esqueci minha senha\".", problem?.Detail);
    }

    [MySqlFact]
    public async Task Register_with_invalid_data_returns_validation_problem_in_portuguese()
    {
        var response = await _client.PostAsJsonAsync("/api/auth/register-organization", new
        {
            organizationName = "",
            organizationType = "Clinic",
            fullName = "Pessoa",
            email = "email-invalido",
            password = "curta",
        }, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(TestContext.Current.CancellationToken);
        Assert.NotNull(problem);
        Assert.Contains("Informe um e-mail válido.", problem.Errors["Email"]);
        Assert.Contains(problem.Errors.Keys, k => k == "OrganizationName");
        Assert.Contains(problem.Errors.Keys, k => k == "Password");
    }

    [MySqlFact]
    public async Task Login_with_wrong_password_returns_generic_401()
    {
        var email = UniqueEmail("login");
        await RegisterAsync(_client, email: email);

        var response = await LoginAsync(_client, email, "SenhaErrada123");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(TestContext.Current.CancellationToken);
        Assert.Equal(AuthService.InvalidCredentialsMessage, problem?.Detail);
        Assert.Null(GetRefreshSetCookie(response));
    }

    [MySqlFact]
    public async Task Login_then_me_returns_session_with_active_organization()
    {
        var email = UniqueEmail("me");
        var registered = await RegisterAsync(_client, email: email);

        var login = await LoginAsync(_client, email);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var session = await ReadSessionAsync(login);

        var me = await _client.SendAsync(HttpMethod.Get, "/api/auth/me", session.AccessToken);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var body = await me.Content.ReadFromJsonAsync<SessionResponse>(Json, TestContext.Current.CancellationToken);
        Assert.Equal(email, body?.User.Email);
        Assert.Equal(registered.Session.ActiveOrganization.Id, body?.ActiveOrganization.Id);
    }

    [MySqlFact]
    public async Task Refresh_rotates_token_and_reuse_of_old_token_revokes_the_whole_chain()
    {
        var registered = await RegisterAsync(_client);
        Assert.NotNull(registered.RefreshCookie);

        // Rotação: o token antigo é trocado por um novo.
        var refreshed = await _client.SendAsync(HttpMethod.Post, "/api/auth/refresh", refreshCookie: registered.RefreshCookie);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var rotated = await ReadSessionAsync(refreshed);
        Assert.NotNull(rotated.RefreshCookie);
        Assert.NotEqual(registered.RefreshCookie, rotated.RefreshCookie);

        // Reuso do token já rotacionado fora da janela de concorrência (simula 1 minuto depois):
        // rejeitado e a cadeia inteira é revogada.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var hash = TokenService.HashRefreshToken(registered.RefreshCookie);
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().RefreshTokens
                .Where(t => t.TokenHash == hash)
                .ExecuteUpdateAsync(t => t.SetProperty(x => x.RevokedAtUtc, DateTime.UtcNow.AddMinutes(-1)), TestContext.Current.CancellationToken);
        }

        var reuse = await _client.SendAsync(HttpMethod.Post, "/api/auth/refresh", refreshCookie: registered.RefreshCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);
        Assert.Contains("expires=", GetRefreshSetCookie(reuse), StringComparison.OrdinalIgnoreCase);

        var afterReuse = await _client.SendAsync(HttpMethod.Post, "/api/auth/refresh", refreshCookie: rotated.RefreshCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, afterReuse.StatusCode);
    }

    [MySqlFact]
    public async Task Refresh_without_cookie_returns_401()
    {
        var response = await _client.SendAsync(HttpMethod.Post, "/api/auth/refresh");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [MySqlFact]
    public async Task Logout_revokes_refresh_token()
    {
        var registered = await RegisterAsync(_client);

        var logout = await _client.SendAsync(HttpMethod.Post, "/api/auth/logout", refreshCookie: registered.RefreshCookie);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        var refresh = await _client.SendAsync(HttpMethod.Post, "/api/auth/refresh", refreshCookie: registered.RefreshCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }
}
