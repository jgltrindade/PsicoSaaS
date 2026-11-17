using System.Net;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using PsicoSaaS.Infrastructure.Auth;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;
using static PsicoSaaS.Tests.Integration.Infrastructure.ClinicScenario;

namespace PsicoSaaS.Tests.Integration;

/// <summary>Achado M1: encerrar a sessão invalida o access token na hora, sem esperar os 15 minutos.</summary>
[Collection(MySqlTestGroup.Name)]
public sealed class SessionRevocationTests(PsicoSaaSApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateApiClient();

    private async Task<HttpStatusCode> MeAsync(string accessToken) =>
        (await _client.SendAsync(HttpMethod.Get, "/api/auth/me", accessToken)).StatusCode;

    [MySqlFact]
    public async Task Logout_invalidates_the_access_token_of_that_session_only()
    {
        var email = UniqueEmail("logout");
        var laptop = await RegisterAsync(_client, email: email);
        var phone = await ReadSessionAsync(await LoginAsync(_client, email));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(laptop.AccessToken));

        Assert.Equal(HttpStatusCode.NoContent, (await _client.SendAsync(HttpMethod.Post, "/api/auth/logout", refreshCookie: laptop.RefreshCookie)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(laptop.AccessToken));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(phone.AccessToken));
    }

    [MySqlFact]
    public async Task Password_reset_invalidates_access_tokens_on_every_device()
    {
        var email = UniqueEmail("reset-sessao");
        var laptop = await RegisterAsync(_client, email: email);
        var phone = await ReadSessionAsync(await LoginAsync(_client, email));

        await _client.SendAsync(HttpMethod.Post, "/api/auth/forgot-password", body: new { email });
        var query = QueryHelpers.ParseQuery(factory.Emails.LatestLink(email, "/redefinir-senha").Query);
        var reset = await _client.SendAsync(HttpMethod.Post, "/api/auth/reset-password",
            body: new { userId = query["uid"].ToString(), token = query["token"].ToString(), newPassword = "SenhaNova2027" });
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(laptop.AccessToken));
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(phone.AccessToken));
    }

    [MySqlFact]
    public async Task Refresh_keeps_the_session_alive_for_old_and_new_access_tokens()
    {
        var session = await RegisterAsync(_client);
        var refreshed = await ReadSessionAsync(await _client.SendAsync(HttpMethod.Post, "/api/auth/refresh", refreshCookie: session.RefreshCookie));

        // Mesma sessão (mesma família): o token anterior expira sozinho em até 15 minutos.
        Assert.Equal(HttpStatusCode.OK, await MeAsync(session.AccessToken));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(refreshed.AccessToken));
    }

    [MySqlFact]
    public async Task Switching_organization_ends_the_previous_session()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var member = clinic.Psychologist;
        var ownOrganization = await RegisterAsync(_client);
        await InviteAsync(_client, ownOrganization, member.Session.User.Email, OrganizationRole.Receptionist);
        var inOwnOrganization = await ReadSessionAsync(await AcceptInvitationAsync(_client, InvitationToken(member.Session.User.Email), TestPassword));

        var switched = await ReadSessionAsync(await _client.SendAsync(HttpMethod.Post, "/api/organizations/switch", inOwnOrganization.AccessToken,
            refreshCookie: inOwnOrganization.RefreshCookie, body: new { organizationId = clinic.OrganizationId }));

        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(inOwnOrganization.AccessToken));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(switched.AccessToken));
    }

    [MySqlFact]
    public async Task Validly_signed_token_without_or_with_unknown_session_is_rejected()
    {
        var session = await RegisterAsync(_client);
        var jwt = factory.Services.GetRequiredService<IOptions<JwtOptions>>().Value;
        var original = new JsonWebToken(session.AccessToken);

        string Sign(Guid? sessionId)
        {
            var claims = new Dictionary<string, object>
            {
                [AppClaimTypes.Subject] = original.Subject,
                [AppClaimTypes.OrganizationId] = original.GetClaim(AppClaimTypes.OrganizationId).Value,
                [AppClaimTypes.MembershipId] = original.GetClaim(AppClaimTypes.MembershipId).Value,
            };
            if (sessionId is { } sid)
            {
                claims[AppClaimTypes.SessionId] = sid.ToString();
            }

            return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = jwt.Issuer,
                Audience = jwt.Audience,
                Expires = DateTime.UtcNow.AddMinutes(10),
                Claims = claims,
                SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(jwt.GetSigningKeyBytes()), SecurityAlgorithms.HmacSha256),
            });
        }

        // Tokens emitidos antes da correção não têm "sid": o Angular renova pelo cookie e segue normalmente.
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(Sign(null)));
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync(Sign(Guid.NewGuid())));
        Assert.Equal(HttpStatusCode.OK, await MeAsync(Sign(Guid.Parse(original.GetClaim(AppClaimTypes.SessionId).Value))));
    }
}
