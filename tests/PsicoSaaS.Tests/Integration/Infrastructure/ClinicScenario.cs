using System.Net;
using System.Net.Http.Json;
using PsicoSaaS.Application.Patients;
using PsicoSaaS.Application.Team;
using PsicoSaaS.Domain.Enums;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;

namespace PsicoSaaS.Tests.Integration.Infrastructure;

/// <summary>
/// Clínica de teste criada pela própria API: Owner (sem papel clínico) e membros com cada papel,
/// todos autenticados. Cada cenário usa e-mails únicos, isolando os testes entre si.
/// </summary>
public sealed record ClinicScenario(
    TestSession Owner,
    TestSession ClinicAdmin,
    TestSession Psychologist,
    TestSession OtherPsychologist,
    TestSession Receptionist,
    TestSession Financial)
{
    public Guid OrganizationId => Owner.Session.ActiveOrganization.Id;

    public static async Task<ClinicScenario> CreateAsync(HttpClient client)
    {
        var owner = await RegisterAsync(client, OrganizationType.Clinic, ownerIsPsychologist: false);

        return new ClinicScenario(
            owner,
            await AddMemberAndLoginAsync(client, owner, "admin", OrganizationRole.ClinicAdmin),
            await AddMemberAndLoginAsync(client, owner, "psi1", OrganizationRole.Psychologist),
            await AddMemberAndLoginAsync(client, owner, "psi2", OrganizationRole.Psychologist),
            await AddMemberAndLoginAsync(client, owner, "recepcao", OrganizationRole.Receptionist),
            await AddMemberAndLoginAsync(client, owner, "financeiro", OrganizationRole.Financial));
    }

    public static async Task<TestSession> AddMemberAndLoginAsync(HttpClient client, TestSession manager, string prefix, params OrganizationRole[] roles)
    {
        var email = UniqueEmail(prefix);
        var response = await client.SendAsync(HttpMethod.Post, "/api/team/members", manager.AccessToken, body: new
        {
            fullName = $"Membro {prefix}",
            email,
            roles = roles.Select(r => r.ToString()).ToArray(),
            initialPassword = TestPassword,
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var login = await LoginAsync(client, email);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return await ReadSessionAsync(login);
    }

    public static async Task<PatientDetailDto> CreatePatientAsync(HttpClient client, TestSession session, string name = "Paciente Teste", Guid[]? professionals = null)
    {
        var response = await client.SendAsync(HttpMethod.Post, "/api/patients", session.AccessToken, body: new
        {
            fullName = name,
            phone = "(11) 98765-4321",
            email = "paciente@exemplo.test",
            professionalUserIds = professionals ?? [],
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var patient = await response.Content.ReadFromJsonAsync<PatientDetailDto>(Json, TestContext.Current.CancellationToken);
        Assert.NotNull(patient);
        return patient;
    }

    public static async Task<TeamMemberDto> FindMemberAsync(HttpClient client, TestSession manager, Guid userId)
    {
        var members = await client.SendAsync(HttpMethod.Get, "/api/team/members", manager.AccessToken);
        var list = await members.Content.ReadFromJsonAsync<List<TeamMemberDto>>(Json, TestContext.Current.CancellationToken);
        return Assert.Single(list!, m => m.UserId == userId);
    }
}
