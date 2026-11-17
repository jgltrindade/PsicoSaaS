using System.Net;
using System.Net.Http.Json;
using PsicoSaaS.Application.Patients;
using PsicoSaaS.Application.Team;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;
using static PsicoSaaS.Tests.Integration.Infrastructure.ClinicScenario;

namespace PsicoSaaS.Tests.Integration;

[Collection(MySqlTestGroup.Name)]
public sealed class TeamTests(PsicoSaaSApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateApiClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [MySqlFact]
    public async Task Owner_adds_member_who_can_log_in_with_assigned_roles()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);

        var members = await _client.SendAsync(HttpMethod.Get, "/api/team/members", clinic.Owner.AccessToken);
        var list = await members.Content.ReadFromJsonAsync<List<TeamMemberDto>>(Json, Ct);
        Assert.Equal(6, list!.Count);
        Assert.True(Assert.Single(list, m => m.IsCurrentUser).Roles.SequenceEqual([OrganizationRole.Owner]));
        Assert.Equal([OrganizationRole.Receptionist], Assert.Single(list, m => m.UserId == clinic.Receptionist.Session.User.Id).Roles);
        Assert.Equal([OrganizationRole.Receptionist], clinic.Receptionist.Session.ActiveOrganization.Roles);
    }

    [MySqlFact]
    public async Task Existing_user_is_associated_without_changing_password()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var otherOrganization = await RegisterAsync(_client);

        var add = await _client.SendAsync(HttpMethod.Post, "/api/team/members", clinic.Owner.AccessToken, body: new
        {
            fullName = "Nome Ignorado",
            email = otherOrganization.Session.User.Email,
            roles = new[] { "Psychologist" },
        });
        Assert.Equal(HttpStatusCode.Created, add.StatusCode);

        var login = await LoginAsync(_client, otherOrganization.Session.User.Email);
        var session = await ReadSessionAsync(login);
        Assert.Equal(2, session.Session.Organizations.Count);

        var duplicate = await _client.SendAsync(HttpMethod.Post, "/api/team/members", clinic.Owner.AccessToken, body: new
        {
            fullName = "Nome",
            email = otherOrganization.Session.User.Email,
            roles = new[] { "Psychologist" },
        });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, duplicate.StatusCode);
    }

    [MySqlFact]
    public async Task New_user_requires_initial_password()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);

        var response = await _client.SendAsync(HttpMethod.Post, "/api/team/members", clinic.Owner.AccessToken, body: new
        {
            fullName = "Sem Senha",
            email = UniqueEmail("semsenha"),
            roles = new[] { "Receptionist" },
        });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [MySqlFact]
    public async Task Non_managers_cannot_access_team_management()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);

        foreach (var session in new[] { clinic.Receptionist, clinic.Financial, clinic.Psychologist })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Get, "/api/team/members", session.AccessToken)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Post, "/api/team/members", session.AccessToken,
                body: new { fullName = "X Y Z", email = UniqueEmail("x"), roles = new[] { "Owner" }, initialPassword = TestPassword })).StatusCode);
        }

        // Lista de psicólogos (para vínculos e agenda) é acessível a todos os membros.
        var professionals = await _client.SendAsync(HttpMethod.Get, "/api/team/professionals", clinic.Financial.AccessToken);
        var list = await professionals.Content.ReadFromJsonAsync<List<ProfessionalDto>>(Json, Ct);
        Assert.Equal(2, list!.Count);
    }

    [MySqlFact]
    public async Task Clinic_admin_cannot_grant_or_remove_owner_role()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);

        var grant = await _client.SendAsync(HttpMethod.Post, "/api/team/members", clinic.ClinicAdmin.AccessToken,
            body: new { fullName = "Novo Owner", email = UniqueEmail("owner2"), roles = new[] { "Owner" }, initialPassword = TestPassword });
        Assert.Equal(HttpStatusCode.Forbidden, grant.StatusCode);

        var ownerMember = await FindMemberAsync(_client, clinic.Owner, clinic.Owner.Session.User.Id);
        var demote = await _client.SendAsync(HttpMethod.Put, $"/api/team/members/{ownerMember.MembershipId}/roles", clinic.ClinicAdmin.AccessToken,
            body: new { roles = new[] { "Receptionist" } });
        Assert.Equal(HttpStatusCode.Forbidden, demote.StatusCode);

        // ClinicAdmin pode conceder papéis não proprietários.
        var receptionist = await FindMemberAsync(_client, clinic.Owner, clinic.Receptionist.Session.User.Id);
        var promote = await _client.SendAsync(HttpMethod.Put, $"/api/team/members/{receptionist.MembershipId}/roles", clinic.ClinicAdmin.AccessToken,
            body: new { roles = new[] { "Receptionist", "Financial" } });
        Assert.Equal(HttpStatusCode.OK, promote.StatusCode);
    }

    [MySqlFact]
    public async Task Organization_keeps_at_least_one_active_owner()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var ownerMember = await FindMemberAsync(_client, clinic.Owner, clinic.Owner.Session.User.Id);

        var removeLastOwner = await _client.SendAsync(HttpMethod.Put, $"/api/team/members/{ownerMember.MembershipId}/roles", clinic.Owner.AccessToken,
            body: new { roles = new[] { "ClinicAdmin" } });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, removeLastOwner.StatusCode);

        var selfDeactivate = await _client.SendAsync(HttpMethod.Post, $"/api/team/members/{ownerMember.MembershipId}/deactivate", clinic.Owner.AccessToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, selfDeactivate.StatusCode);
    }

    [MySqlFact]
    public async Task Role_change_takes_effect_on_next_request_without_new_login()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var member = await FindMemberAsync(_client, clinic.Owner, clinic.Financial.Session.User.Id);

        var before = await _client.SendAsync(HttpMethod.Post, "/api/patients", clinic.Financial.AccessToken, body: new { fullName = "Paciente Papel", phone = "11987654321" });
        Assert.Equal(HttpStatusCode.Forbidden, before.StatusCode);

        await _client.SendAsync(HttpMethod.Put, $"/api/team/members/{member.MembershipId}/roles", clinic.Owner.AccessToken,
            body: new { roles = new[] { "Financial", "Receptionist" } });

        var after = await _client.SendAsync(HttpMethod.Post, "/api/patients", clinic.Financial.AccessToken, body: new { fullName = "Paciente Papel", phone = "11987654321" });
        Assert.Equal(HttpStatusCode.Created, after.StatusCode);
    }

    [MySqlFact]
    public async Task Deactivated_member_loses_access_and_cannot_log_in()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var member = await FindMemberAsync(_client, clinic.Owner, clinic.Receptionist.Session.User.Id);

        var deactivate = await _client.SendAsync(HttpMethod.Post, $"/api/team/members/{member.MembershipId}/deactivate", clinic.Owner.AccessToken);
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
        Assert.False((await deactivate.Content.ReadFromJsonAsync<TeamMemberDto>(Json, Ct))!.IsActive);

        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.SendAsync(HttpMethod.Get, "/api/patients", clinic.Receptionist.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await LoginAsync(_client, clinic.Receptionist.Session.User.Email)).StatusCode);

        var reactivate = await _client.SendAsync(HttpMethod.Post, $"/api/team/members/{member.MembershipId}/activate", clinic.Owner.AccessToken);
        Assert.Equal(HttpStatusCode.OK, reactivate.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(_client, clinic.Receptionist.Session.User.Email)).StatusCode);
    }

    [MySqlFact]
    public async Task Team_management_does_not_reach_other_organizations()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var otherOrganization = await RegisterAsync(_client, OrganizationType.Clinic);
        var foreignMember = await FindMemberAsync(_client, otherOrganization, otherOrganization.Session.User.Id);

        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Put, $"/api/team/members/{foreignMember.MembershipId}/roles", clinic.Owner.AccessToken,
            body: new { roles = new[] { "Receptionist" } })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.SendAsync(HttpMethod.Post, $"/api/team/members/{foreignMember.MembershipId}/deactivate", clinic.Owner.AccessToken)).StatusCode);
    }
}
