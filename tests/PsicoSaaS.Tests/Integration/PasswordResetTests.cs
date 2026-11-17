using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;

namespace PsicoSaaS.Tests.Integration;

[Collection(MySqlTestGroup.Name)]
public sealed class PasswordResetTests(PsicoSaaSApiFactory factory)
{
    private const string NewPassword = "NovaSenha2027";

    private readonly HttpClient _client = factory.CreateApiClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<HttpResponseMessage> ForgotAsync(string email) =>
        await _client.SendAsync(HttpMethod.Post, "/api/auth/forgot-password", body: new { email });

    private async Task<HttpResponseMessage> ResetAsync(string userId, string token, string newPassword = NewPassword) =>
        await _client.SendAsync(HttpMethod.Post, "/api/auth/reset-password", body: new { userId, token, newPassword });

    private (string UserId, string Token) LatestLink(string email)
    {
        var message = factory.PasswordResets.For(email)[^1];
        Assert.Equal("/redefinir-senha", message.ResetLink.AbsolutePath);
        var query = QueryHelpers.ParseQuery(message.ResetLink.Query);
        return (query["uid"].ToString(), query["token"].ToString());
    }

    private static async Task AssertCodeAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Json, Ct);
        Assert.Equal(code, problem!.Extensions["code"]?.ToString());
    }

    [MySqlFact]
    public async Task Forgot_password_answers_the_same_for_unknown_and_existing_accounts()
    {
        var email = UniqueEmail("reset");
        await RegisterAsync(_client, email: email);

        var existing = await ForgotAsync(email);
        var unknown = await ForgotAsync(UniqueEmail("ninguem"));

        Assert.Equal(HttpStatusCode.Accepted, existing.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, unknown.StatusCode);
        Assert.Equal(string.Empty, await existing.Content.ReadAsStringAsync(Ct));
        Assert.Equal(string.Empty, await unknown.Content.ReadAsStringAsync(Ct));
        Assert.Single(factory.PasswordResets.For(email));
    }

    [MySqlFact]
    public async Task Reset_changes_password_ends_all_sessions_and_token_is_single_use()
    {
        var email = UniqueEmail("reset");
        var registered = await RegisterAsync(_client, email: email);
        var otherDevice = await ReadSessionAsync(await LoginAsync(_client, email));

        await ForgotAsync(email);
        var (userId, token) = LatestLink(email);
        Assert.Equal(registered.Session.User.Id.ToString(), userId);

        await AssertCodeAsync(await ResetAsync(userId, token, newPassword: "semdigitosaqui"), "auth.reset-password");

        var reset = await ResetAsync(userId, token);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);

        foreach (var cookie in new[] { registered.RefreshCookie, otherDevice.RefreshCookie })
        {
            var refresh = await _client.SendAsync(HttpMethod.Post, "/api/auth/refresh", refreshCookie: cookie);
            Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(_client, email)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(_client, email, NewPassword)).StatusCode);

        // O security stamp mudou: o mesmo link não pode ser usado de novo.
        await AssertCodeAsync(await ResetAsync(userId, token, "OutraSenha2028"), "auth.reset-invalid");
    }

    [MySqlFact]
    public async Task Reset_rejects_tampered_token_and_token_of_another_user()
    {
        var email = UniqueEmail("reset");
        await RegisterAsync(_client, email: email);
        var other = await RegisterAsync(_client);

        await ForgotAsync(email);
        var (userId, token) = LatestLink(email);

        await AssertCodeAsync(await ResetAsync(userId, token[..^4] + "AAAA"), "auth.reset-invalid");
        await AssertCodeAsync(await ResetAsync(userId, "%%%não-é-base64%%%"), "auth.reset-invalid");
        await AssertCodeAsync(await ResetAsync(other.Session.User.Id.ToString(), token), "auth.reset-invalid");
        await AssertCodeAsync(await ResetAsync(Guid.NewGuid().ToString(), token), "auth.reset-invalid");

        // O link legítimo continua válido depois das tentativas inválidas.
        Assert.Equal(HttpStatusCode.NoContent, (await ResetAsync(userId, token)).StatusCode);
    }
}
