using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PsicoSaaS.Application.Auth;
using PsicoSaaS.Infrastructure.Auth;
using PsicoSaaS.Infrastructure.Persistence;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;

namespace PsicoSaaS.Tests.Integration;

/// <summary>Achado M8: expiração absoluta, lista e encerramento de sessões, troca de senha.</summary>
[Collection(MySqlTestGroup.Name)]
public sealed class SessionManagementTests(PsicoSaaSApiFactory factory)
{
    private const string ChromeOnWindows = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0 Safari/537.36";
    private const string FirefoxOnAndroid = "Mozilla/5.0 (Android 14; Mobile; rv:140.0) Gecko/140.0 Firefox/140.0";

    private readonly HttpClient _client = factory.CreateApiClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<TestSession> LoginFromAsync(string email, string ip, string userAgent, string password = TestPassword)
    {
        using var request = Request(HttpMethod.Post, "/api/auth/login", body: new { email, password });
        request.Headers.Add(TestClientAddressStartupFilter.Header, ip);
        request.Headers.UserAgent.ParseAdd(userAgent);
        var response = await _client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadSessionAsync(response);
    }

    private async Task<List<SessionDto>> SessionsAsync(TestSession session) =>
        (await (await _client.SendAsync(HttpMethod.Get, "/api/auth/sessions", session.AccessToken)).Content.ReadFromJsonAsync<List<SessionDto>>(Json, Ct))!;

    private async Task<HttpStatusCode> MeAsync(TestSession session) =>
        (await _client.SendAsync(HttpMethod.Get, "/api/auth/me", session.AccessToken)).StatusCode;

    private async Task<HttpStatusCode> RefreshAsync(TestSession session) =>
        (await _client.SendAsync(HttpMethod.Post, "/api/auth/refresh", refreshCookie: session.RefreshCookie)).StatusCode;

    private static Guid SessionIdOf(TestSession session) =>
        Guid.Parse(new Microsoft.IdentityModel.JsonWebTokens.JsonWebToken(session.AccessToken).GetClaim(AppClaimTypes.SessionId).Value);

    [MySqlFact]
    public async Task Sessions_list_shows_each_device_with_masked_ip_and_the_current_one()
    {
        var email = UniqueEmail("sessoes");
        await RegisterAsync(_client, email: email);
        var laptop = await LoginFromAsync(email, "203.0.113.25", ChromeOnWindows);
        var phone = await LoginFromAsync(email, "198.51.100.7", FirefoxOnAndroid);

        var sessions = await SessionsAsync(laptop);

        Assert.Equal(3, sessions.Count); // cadastro + notebook + celular
        var current = Assert.Single(sessions, s => s.IsCurrent);
        Assert.Equal(SessionIdOf(laptop), current.Id);
        Assert.Equal("Chrome no Windows", current.Device);
        Assert.Equal("203.0.113.x", current.IpAddress);
        var other = Assert.Single(sessions, s => s.Id == SessionIdOf(phone));
        Assert.Equal(("Firefox no Android", "198.51.100.x"), (other.Device, other.IpAddress));
        Assert.All(sessions, s => Assert.InRange((s.AbsoluteExpiresAtUtc - s.StartedAtUtc).TotalDays, 29.9, 30.1));
    }

    [MySqlFact]
    public async Task Revoking_another_session_ends_it_immediately_and_keeps_the_current()
    {
        var email = UniqueEmail("encerrar");
        await RegisterAsync(_client, email: email);
        var laptop = await LoginFromAsync(email, "203.0.113.1", ChromeOnWindows);
        var phone = await LoginFromAsync(email, "203.0.113.2", FirefoxOnAndroid);

        var revoke = await _client.SendAsync(HttpMethod.Delete, $"/api/auth/sessions/{SessionIdOf(phone)}", laptop.AccessToken);
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        Assert.Null(GetRefreshSetCookie(revoke)); // não mexe no cookie de quem pediu

        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(phone));
        Assert.Equal(HttpStatusCode.Unauthorized, await RefreshAsync(phone));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(laptop));
        Assert.DoesNotContain(await SessionsAsync(laptop), s => s.Id == SessionIdOf(phone));
    }

    [MySqlFact]
    public async Task Revoking_the_current_session_logs_out_and_sessions_of_others_are_not_found()
    {
        var mine = await RegisterAsync(_client);
        var someoneElse = await RegisterAsync(_client);

        var foreign = await _client.SendAsync(HttpMethod.Delete, $"/api/auth/sessions/{SessionIdOf(someoneElse)}", mine.AccessToken);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.OK, await MeAsync(someoneElse));

        var own = await _client.SendAsync(HttpMethod.Delete, $"/api/auth/sessions/{SessionIdOf(mine)}", mine.AccessToken);
        Assert.Equal(HttpStatusCode.NoContent, own.StatusCode);
        Assert.Contains("expires=", GetRefreshSetCookie(own), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(mine));
    }

    [MySqlFact]
    public async Task Revoke_others_keeps_only_the_current_session()
    {
        var email = UniqueEmail("outras");
        var first = await RegisterAsync(_client, email: email);
        var second = await LoginFromAsync(email, "203.0.113.3", FirefoxOnAndroid);
        var third = await LoginFromAsync(email, "203.0.113.4", ChromeOnWindows);

        var response = await _client.SendAsync(HttpMethod.Post, "/api/auth/sessions/revoke-others", third.AccessToken);
        Assert.Equal(2, (await response.Content.ReadFromJsonAsync<RevokedSessions>(Json, Ct))!.Revoked);

        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(first));
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(second));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(third));
        Assert.Equal(SessionIdOf(third), Assert.Single(await SessionsAsync(third)).Id);
    }

    [MySqlFact]
    public async Task Refresh_keeps_session_start_and_never_passes_the_absolute_limit()
    {
        var session = await RegisterAsync(_client);
        var sessionId = SessionIdOf(session);
        var limit = DateTime.UtcNow.AddMinutes(10);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().RefreshTokens
                .Where(t => t.FamilyId == sessionId)
                .ExecuteUpdateAsync(t => t.SetProperty(x => x.SessionExpiresAtUtc, limit), Ct);
        }

        var refreshed = await ReadSessionAsync(await _client.SendAsync(HttpMethod.Post, "/api/auth/refresh", refreshCookie: session.RefreshCookie));

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var tokens = await scope.ServiceProvider.GetRequiredService<AppDbContext>().RefreshTokens
                .Where(t => t.FamilyId == sessionId).OrderBy(t => t.CreatedAtUtc).ToListAsync(Ct);
            Assert.Equal(2, tokens.Count);
            Assert.Equal(tokens[0].SessionStartedAtUtc, tokens[1].SessionStartedAtUtc);
            Assert.True(tokens[1].ExpiresAtUtc <= limit.AddSeconds(1), "A renovação não pode passar do limite absoluto.");

            // Limite absoluto atingido: nem o access token nem a renovação valem mais.
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().RefreshTokens
                .Where(t => t.FamilyId == sessionId)
                .ExecuteUpdateAsync(t => t.SetProperty(x => x.SessionExpiresAtUtc, DateTime.UtcNow.AddSeconds(-1))
                    .SetProperty(x => x.ExpiresAtUtc, DateTime.UtcNow.AddSeconds(-1)), Ct);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(refreshed));
        Assert.Equal(HttpStatusCode.Unauthorized, await RefreshAsync(refreshed));
    }

    [MySqlFact]
    public async Task Changing_password_requires_the_current_one_and_ends_every_previous_session()
    {
        var email = UniqueEmail("trocasenha");
        var laptop = await RegisterAsync(_client, email: email);
        var phone = await LoginFromAsync(email, "203.0.113.9", FirefoxOnAndroid);

        async Task AssertCodeAsync(object body, string code)
        {
            var response = await _client.SendAsync(HttpMethod.Post, "/api/auth/change-password", laptop.AccessToken, body: body);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
            Assert.Equal(code, (await response.Content.ReadFromJsonAsync<ProblemDetails>(Json, Ct))!.Extensions["code"]?.ToString());
        }

        await AssertCodeAsync(new { currentPassword = "SenhaErrada123", newPassword = "SenhaNova2027" }, "auth.current-password-invalid");
        await AssertCodeAsync(new { currentPassword = TestPassword, newPassword = TestPassword }, "auth.password-unchanged");
        await AssertCodeAsync(new { currentPassword = TestPassword, newPassword = "semnumeros" }, "auth.password-invalid");

        var changed = await _client.SendAsync(HttpMethod.Post, "/api/auth/change-password", laptop.AccessToken,
            body: new { currentPassword = TestPassword, newPassword = "SenhaNova2027" });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var renewed = await ReadSessionAsync(changed);
        Assert.NotNull(renewed.RefreshCookie);

        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(laptop));
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(phone));
        Assert.Equal(HttpStatusCode.Unauthorized, await RefreshAsync(phone));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(renewed));
        Assert.Single(await SessionsAsync(renewed));

        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(_client, email)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(_client, email, "SenhaNova2027")).StatusCode);
    }

    [MySqlFact]
    public async Task Current_password_guessing_is_throttled()
    {
        var session = await RegisterAsync(_client);
        for (var i = 0; i < 5; i++)
        {
            await _client.SendAsync(HttpMethod.Post, "/api/auth/change-password", session.AccessToken,
                body: new { currentPassword = $"Errada{i}Senha99", newPassword = "SenhaNova2027" });
        }

        var blocked = await _client.SendAsync(HttpMethod.Post, "/api/auth/change-password", session.AccessToken,
            body: new { currentPassword = TestPassword, newPassword = "SenhaNova2027" });
        Assert.Equal("auth.password-attempts-blocked", (await blocked.Content.ReadFromJsonAsync<ProblemDetails>(Json, Ct))!.Extensions["code"]?.ToString());
    }

    private sealed record RevokedSessions(int Revoked);
}
