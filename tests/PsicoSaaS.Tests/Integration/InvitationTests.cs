using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using PsicoSaaS.Application.Team;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;
using static PsicoSaaS.Tests.Integration.Infrastructure.ClinicScenario;

namespace PsicoSaaS.Tests.Integration;

/// <summary>
/// Convites (correção do achado A1 da auditoria): adicionar alguém exige o aceite da própria pessoa e
/// o gestor nunca vê dados nem a existência de contas de outras organizações.
/// </summary>
[Collection(MySqlTestGroup.Name)]
public sealed class InvitationTests(PsicoSaaSApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateApiClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        Assert.Equal(expected, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>(Json, Ct))!;
    }

    private static async Task AssertCodeAsync(HttpResponseMessage response, string code)
    {
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Json, Ct);
        Assert.Equal(code, problem!.Extensions["code"]?.ToString());
    }

    private async Task<HttpResponseMessage> PostInviteAsync(TestSession manager, string email, string fullName = "Nome Digitado Pelo Gestor") =>
        await _client.SendAsync(HttpMethod.Post, "/api/team/invitations", manager.AccessToken,
            body: new { fullName, email, roles = new[] { "Psychologist" } });

    private async Task<InvitationPreviewDto> PreviewAsync(string token) =>
        await ReadAsync<InvitationPreviewDto>(await _client.SendAsync(HttpMethod.Post, "/api/invitations/preview", body: new { token }));

    private async Task<int> MemberCountAsync(TestSession manager) =>
        (await ReadAsync<List<TeamMemberDto>>(await _client.SendAsync(HttpMethod.Get, "/api/team/members", manager.AccessToken))).Count;

    [MySqlFact]
    public async Task Manager_cannot_tell_whether_an_email_already_has_an_account()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var outsider = await RegisterAsync(_client); // conta real em outra organização ("Pessoa de Teste")
        var membersBefore = await MemberCountAsync(clinic.Owner);

        var existingResponse = await PostInviteAsync(clinic.Owner, outsider.Session.User.Email);
        var newResponse = await PostInviteAsync(clinic.Owner, UniqueEmail("novo"));
        var existing = await ReadAsync<InvitationDto>(existingResponse, HttpStatusCode.Created);
        var created = await ReadAsync<InvitationDto>(newResponse, HttpStatusCode.Created);

        // Mesma forma de resposta; o nome é o digitado pelo gestor, nunca o da conta existente.
        Assert.Equal("Nome Digitado Pelo Gestor", existing.FullName);
        Assert.Equal(existing.Status, created.Status);
        Assert.Equal(existing.Roles, created.Roles);
        Assert.Equal(existing.FullName, created.FullName);
        Assert.Equal(InvitationStatus.Pending, existing.Status);
        var json = await existingResponse.Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain("Pessoa de Teste", json, StringComparison.Ordinal);
        Assert.DoesNotContain(outsider.Session.User.Id.ToString(), json, StringComparison.Ordinal);

        // Ninguém entra na organização sem aceitar.
        Assert.Equal(membersBefore, await MemberCountAsync(clinic.Owner));
        var outsiderLogin = await ReadSessionAsync(await LoginAsync(_client, outsider.Session.User.Email));
        Assert.Single(outsiderLogin.Session.Organizations);

        // A mensagem enviada também é igual nos dois casos (só muda o link).
        var bodies = new[] { outsider.Session.User.Email, created.Email }
            .Select(e => factory.Emails.For(e)[^1].Body.Split("http")[0])
            .ToList();
        Assert.Equal(bodies[0], bodies[1]);
    }

    [MySqlFact]
    public async Task Existing_account_joins_only_with_its_own_password_which_is_not_changed()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var outsider = await RegisterAsync(_client);
        var email = outsider.Session.User.Email;
        await PostInviteAsync(clinic.Owner, email);
        var token = InvitationToken(email);

        var preview = await PreviewAsync(token);
        Assert.True(preview.AccountExists);
        Assert.Equal(clinic.Owner.Session.ActiveOrganization.Name, preview.OrganizationName);
        Assert.Equal([OrganizationRole.Psychologist], preview.Roles);

        // Quem só tem o link (ex.: o gestor) não consegue entrar na conta alheia.
        await AssertCodeAsync(await AcceptInvitationAsync(_client, token, "SenhaDoGestor123"), "invitation.password");

        var accepted = await AcceptInvitationAsync(_client, token, TestPassword);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        var session = await ReadSessionAsync(accepted);
        Assert.Equal(clinic.OrganizationId, session.Session.ActiveOrganization.Id);
        Assert.Equal(2, session.Session.Organizations.Count);
        Assert.NotNull(session.RefreshCookie);

        // Senha preservada e link de uso único.
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(_client, email)).StatusCode);
        await AssertCodeAsync(await AcceptInvitationAsync(_client, token, TestPassword), "invitation.invalid");

        // Já é membro: novo convite é recusado (informação que o gestor já vê na lista de membros).
        await AssertCodeAsync(await PostInviteAsync(clinic.Owner, email), "team.already-member");
    }

    [MySqlFact]
    public async Task New_account_is_created_by_the_invited_person()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var email = UniqueEmail("convidado");
        await InviteAsync(_client, clinic.ClinicAdmin, email, OrganizationRole.Receptionist, OrganizationRole.Financial);
        var token = InvitationToken(email);

        Assert.False((await PreviewAsync(token)).AccountExists);
        await AssertCodeAsync(await AcceptInvitationAsync(_client, token, "fraca"), "invitation.user-invalid");

        var session = await ReadSessionAsync(await AcceptInvitationAsync(_client, token, "SenhaPropria2027", fullName: "Nome Escolhido"));
        Assert.Equal("Nome Escolhido", session.Session.User.FullName);
        Assert.Equal([OrganizationRole.Receptionist, OrganizationRole.Financial], session.Session.ActiveOrganization.Roles);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(_client, email, "SenhaPropria2027")).StatusCode);
    }

    [MySqlFact]
    public async Task Reissued_and_revoked_invitations_stop_working()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var other = await ClinicScenario.CreateAsync(_client);
        var email = UniqueEmail("reenvio");

        await PostInviteAsync(clinic.Owner, email);
        var firstToken = InvitationToken(email);
        var second = await ReadAsync<InvitationDto>(await PostInviteAsync(clinic.Owner, email), HttpStatusCode.Created);
        var secondToken = InvitationToken(email);
        Assert.NotEqual(firstToken, secondToken);

        await AssertCodeAsync(await AcceptInvitationAsync(_client, firstToken, TestPassword), "invitation.invalid");

        var pending = await ReadAsync<List<InvitationDto>>(await _client.SendAsync(HttpMethod.Get, "/api/team/invitations", clinic.Owner.AccessToken));
        Assert.Equal(second.Id, Assert.Single(pending).Id);

        // Outra organização não enxerga nem cancela o convite.
        Assert.Empty(await ReadAsync<List<InvitationDto>>(await _client.SendAsync(HttpMethod.Get, "/api/team/invitations", other.Owner.AccessToken)));
        Assert.Equal(HttpStatusCode.NotFound,
            (await _client.SendAsync(HttpMethod.Post, $"/api/team/invitations/{second.Id}/revoke", other.Owner.AccessToken)).StatusCode);

        var revoked = await ReadAsync<InvitationDto>(await _client.SendAsync(HttpMethod.Post, $"/api/team/invitations/{second.Id}/revoke", clinic.Owner.AccessToken));
        Assert.Equal(InvitationStatus.Revoked, revoked.Status);
        await AssertCodeAsync(await AcceptInvitationAsync(_client, secondToken, TestPassword), "invitation.invalid");
        await AssertCodeAsync(await _client.SendAsync(HttpMethod.Post, "/api/invitations/preview", body: new { token = secondToken }), "invitation.invalid");
    }

    [MySqlFact]
    public async Task Repeated_wrong_passwords_lock_the_account()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var outsider = await RegisterAsync(_client);
        await PostInviteAsync(clinic.Owner, outsider.Session.User.Email);
        var token = InvitationToken(outsider.Session.User.Email);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            await AssertCodeAsync(await AcceptInvitationAsync(_client, token, "SenhaErrada123"), "invitation.password");
        }

        // Bloqueio gravado (não desfeito por rollback): nem a senha correta passa agora.
        await AssertCodeAsync(await AcceptInvitationAsync(_client, token, TestPassword), "invitation.locked");
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(_client, outsider.Session.User.Email)).StatusCode);
    }
}
