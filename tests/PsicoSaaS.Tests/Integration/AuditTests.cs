using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PsicoSaaS.Application.Auditing;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Infrastructure.Persistence;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;
using static PsicoSaaS.Tests.Integration.Infrastructure.ClinicScenario;

namespace PsicoSaaS.Tests.Integration;

/// <summary>Achado M10: eventos de segurança registrados sem segredos e consulta com permissões e filtros.</summary>
[Collection(MySqlTestGroup.Name)]
public sealed class AuditTests(PsicoSaaSApiFactory factory)
{
    private const string SecretPassword = "SegredoQueNaoPodeVazar123";

    private readonly HttpClient _client = factory.CreateApiClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<PagedResult<AuditEventDto>> EventsAsync(TestSession session, string query = "")
    {
        var response = await _client.SendAsync(HttpMethod.Get, $"/api/audit/events?pageSize=100{query}", session.AccessToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PagedResult<AuditEventDto>>(Json, Ct))!;
    }

    [MySqlFact]
    public async Task Authentication_and_reset_events_are_recorded_without_secrets()
    {
        var email = UniqueEmail("auditoria");
        var owner = await RegisterAsync(_client, email: email);
        var unknownEmail = UniqueEmail("desconhecido");

        await LoginAsync(_client, email, SecretPassword);
        await LoginAsync(_client, unknownEmail, SecretPassword);
        await _client.SendAsync(HttpMethod.Post, "/api/auth/forgot-password", body: new { email });
        var link = factory.Emails.LatestLink(email, "/redefinir-senha");
        var query = QueryHelpers.ParseQuery(link.Query);
        await _client.SendAsync(HttpMethod.Post, "/api/auth/reset-password", body: new { userId = query["uid"].ToString(), token = "AAAA" + query["token"], newPassword = SecretPassword });
        await _client.SendAsync(HttpMethod.Post, "/api/auth/reset-password", body: new { userId = query["uid"].ToString(), token = query["token"].ToString(), newPassword = SecretPassword });

        var ownerLogin = await ReadSessionAsync(await LoginAsync(_client, email, SecretPassword));
        var events = (await EventsAsync(ownerLogin, $"&category={AuditCategories.Security}")).Items;
        var types = events.Select(e => e.EventType).ToList();
        Assert.Contains(SecurityEventTypes.LoginFailed, types);
        Assert.Contains(SecurityEventTypes.PasswordResetRequested, types);
        Assert.Contains(SecurityEventTypes.PasswordResetFailed, types);
        Assert.Contains(SecurityEventTypes.PasswordResetCompleted, types);
        Assert.All(events, e => Assert.Equal(owner.Session.User.Id, e.UserId));

        // A tentativa com e-mail inexistente fica registrada, mas não aparece para nenhuma organização.
        Assert.DoesNotContain(events, e => e.Email == unknownEmail);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.True(await db.SecurityEvents.AnyAsync(e => e.Email == unknownEmail && e.UserId == null && e.OrganizationId == null, Ct));

        // Nenhum registro (segurança ou operação) contém a senha ou o token do link.
        var token = query["token"].ToString();
        var stored = await db.SecurityEvents.Select(e => (e.Details ?? "") + "|" + (e.Email ?? "") + "|" + e.EventType).ToListAsync(Ct);
        var operations = await db.AuditLogs.IgnoreQueryFilters([AppDbContext.TenantFilter]).Select(a => a.MetadataJson ?? "").ToListAsync(Ct);
        Assert.DoesNotContain(stored.Concat(operations), text => text.Contains(SecretPassword, StringComparison.Ordinal) || text.Contains(token, StringComparison.Ordinal));
    }

    [MySqlFact]
    public async Task Denied_access_is_recorded_and_visible_to_the_owner()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);

        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Get, "/api/charges", clinic.Receptionist.AccessToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Get, "/api/audit/events", clinic.Psychologist.AccessToken)).StatusCode);

        var denied = (await EventsAsync(clinic.Owner, $"&eventType={SecurityEventTypes.AccessDenied}")).Items;
        var receptionist = Assert.Single(denied, e => e.UserId == clinic.Receptionist.Session.User.Id);
        Assert.Equal(clinic.OrganizationId, receptionist.OrganizationId);
        Assert.Contains("GET /api/charges", receptionist.Details, StringComparison.Ordinal);
        Assert.Contains(denied, e => e.UserId == clinic.Psychologist.Session.User.Id && e.Details!.Contains("/api/audit/events", StringComparison.Ordinal));
    }

    [MySqlFact]
    public async Task Only_owners_and_admins_see_audit_and_only_for_their_organizations()
    {
        var clinicA = await ClinicScenario.CreateAsync(_client);
        var clinicB = await ClinicScenario.CreateAsync(_client);

        foreach (var forbidden in new[] { clinicA.Receptionist, clinicA.Financial, clinicA.Psychologist })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(HttpMethod.Get, "/api/audit/events", forbidden.AccessToken)).StatusCode);
        }

        var asAdmin = await EventsAsync(clinicA.ClinicAdmin);
        Assert.NotEmpty(asAdmin.Items);
        Assert.All(asAdmin.Items.Where(e => e.OrganizationId is not null), e => Assert.Equal(clinicA.OrganizationId, e.OrganizationId));

        var otherOrganization = await _client.SendAsync(HttpMethod.Get, $"/api/audit/events?organizationId={clinicB.OrganizationId}", clinicA.Owner.AccessToken);
        Assert.Equal(HttpStatusCode.Forbidden, otherOrganization.StatusCode);

        var filters = (await (await _client.SendAsync(HttpMethod.Get, "/api/audit/filters", clinicA.Owner.AccessToken)).Content.ReadFromJsonAsync<AuditFiltersDto>(Json, Ct))!;
        Assert.Equal(clinicA.OrganizationId, Assert.Single(filters.Organizations).Id);
        Assert.Contains(filters.Users, u => u.Id == clinicA.Receptionist.Session.User.Id);
        Assert.DoesNotContain(filters.Users, u => u.Id == clinicB.Receptionist.Session.User.Id);
        Assert.Contains("team.invitation.created", filters.OperationEventTypes);
    }

    [MySqlFact]
    public async Task Member_login_failure_is_visible_to_its_organization_only()
    {
        var clinicA = await ClinicScenario.CreateAsync(_client);
        var clinicB = await ClinicScenario.CreateAsync(_client);

        await LoginAsync(_client, clinicA.Financial.Session.User.Email, "SenhaErrada123");

        var inA = (await EventsAsync(clinicA.Owner, $"&eventType={SecurityEventTypes.LoginFailed}")).Items;
        Assert.Contains(inA, e => e.UserId == clinicA.Financial.Session.User.Id && e.OrganizationId == null);

        var inB = (await EventsAsync(clinicB.Owner, $"&eventType={SecurityEventTypes.LoginFailed}")).Items;
        Assert.DoesNotContain(inB, e => e.UserId == clinicA.Financial.Session.User.Id);
    }

    [MySqlFact]
    public async Task Filters_by_user_type_category_and_period()
    {
        var clinic = await ClinicScenario.CreateAsync(_client);
        var receptionistId = clinic.Receptionist.Session.User.Id;
        await CreatePatientAsync(_client, clinic.Receptionist, "Paciente Auditoria");

        var byUser = (await EventsAsync(clinic.Owner, $"&userId={receptionistId}")).Items;
        Assert.NotEmpty(byUser);
        Assert.All(byUser, e => Assert.Equal(receptionistId, e.UserId));
        Assert.Contains(byUser, e => e.EventType == "patient.created" && e.Category == AuditCategories.Operation);

        var byType = (await EventsAsync(clinic.Owner, "&eventType=team.invitation.created")).Items;
        Assert.Equal(5, byType.Count);
        Assert.All(byType, e => Assert.Equal(clinic.Owner.Session.User.Id, e.UserId));

        var operationsOnly = (await EventsAsync(clinic.Owner, $"&category={AuditCategories.Operation}")).Items;
        Assert.All(operationsOnly, e => Assert.Equal(AuditCategories.Operation, e.Category));

        var future = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)).ToString("yyyy-MM-dd");
        Assert.Empty((await EventsAsync(clinic.Owner, $"&from={future}&to={future}")).Items);
    }
}
