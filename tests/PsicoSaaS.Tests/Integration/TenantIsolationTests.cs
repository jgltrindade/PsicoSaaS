using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Auth;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Domain.Exceptions;
using PsicoSaaS.Infrastructure.Auth;
using PsicoSaaS.Infrastructure.Identity;
using PsicoSaaS.Infrastructure.Persistence;
using PsicoSaaS.Infrastructure.Tenancy;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;

namespace PsicoSaaS.Tests.Integration;

[Collection(MySqlTestGroup.Name)]
public sealed class TenantIsolationTests(PsicoSaaSApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateApiClient();

    [MySqlFact]
    public async Task User_lists_only_organizations_where_they_are_a_member()
    {
        var tenantA = await RegisterAsync(_client);
        var tenantB = await RegisterAsync(_client, OrganizationType.Clinic);

        var response = await _client.SendAsync(HttpMethod.Get, "/api/organizations", tenantA.AccessToken);
        var organizations = await response.Content.ReadFromJsonAsync<List<OrganizationSummaryDto>>(Json, TestContext.Current.CancellationToken);

        Assert.NotNull(organizations);
        var single = Assert.Single(organizations);
        Assert.Equal(tenantA.Session.ActiveOrganization.Id, single.Id);
        Assert.DoesNotContain(organizations, o => o.Id == tenantB.Session.ActiveOrganization.Id);
    }

    [MySqlFact]
    public async Task Switching_to_an_organization_without_membership_returns_404()
    {
        var tenantA = await RegisterAsync(_client);
        var tenantB = await RegisterAsync(_client);

        var response = await _client.SendAsync(HttpMethod.Post, "/api/organizations/switch", tenantA.AccessToken,
            body: new { organizationId = tenantB.Session.ActiveOrganization.Id });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [MySqlFact]
    public async Task Token_claiming_another_organization_is_rejected_even_when_validly_signed()
    {
        var tenantA = await RegisterAsync(_client);
        var tenantB = await RegisterAsync(_client);

        // Simula um token adulterado com assinatura válida: usuário A com a organização B.
        await using var scope = factory.Services.CreateAsyncScope();
        var tokens = scope.ServiceProvider.GetRequiredService<TokenService>();
        var user = new ApplicationUser { Id = tenantA.Session.User.Id, Email = tenantA.Session.User.Email, FullName = "x" };
        var membershipA = await FindMembershipIdAsync(scope.ServiceProvider, tenantA.Session.User.Id, tenantA.Session.ActiveOrganization.Id);
        // Sessão real de A (sid válido): só a troca de organização no token é adulterada.
        var sessionA = Guid.Parse(new Microsoft.IdentityModel.JsonWebTokens.JsonWebToken(tenantA.AccessToken).GetClaim(AppClaimTypes.SessionId).Value);
        var (forged, _) = tokens.CreateAccessToken(user, tenantB.Session.ActiveOrganization.Id, membershipA, sessionA);

        var response = await _client.SendAsync(HttpMethod.Get, "/api/organizations/current", forged);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [MySqlFact]
    public async Task Deactivated_membership_invalidates_existing_access_token()
    {
        var tenant = await RegisterAsync(_client);
        var before = await _client.SendAsync(HttpMethod.Get, "/api/auth/me", tenant.AccessToken);
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var membershipId = await FindMembershipIdAsync(scope.ServiceProvider, tenant.Session.User.Id, tenant.Session.ActiveOrganization.Id);
            SetTenant(scope.ServiceProvider, tenant.Session.ActiveOrganization.Id, tenant.Session.User.Id, membershipId);
            var membership = await db.OrganizationMemberships.SingleAsync(m => m.Id == membershipId, TestContext.Current.CancellationToken);
            membership.Deactivate();
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        var after = await _client.SendAsync(HttpMethod.Get, "/api/auth/me", tenant.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);

        var refresh = await _client.SendAsync(HttpMethod.Post, "/api/auth/refresh", refreshCookie: tenant.RefreshCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }

    [MySqlFact]
    public async Task Member_of_two_organizations_can_switch_and_receives_new_session()
    {
        var tenantA = await RegisterAsync(_client);
        var tenantB = await RegisterAsync(_client, OrganizationType.Clinic);
        await AddMembershipAsync(tenantB, tenantA.Session.User.Id, OrganizationRole.Psychologist);

        var switched = await _client.SendAsync(HttpMethod.Post, "/api/organizations/switch", tenantA.AccessToken, tenantA.RefreshCookie,
            new { organizationId = tenantB.Session.ActiveOrganization.Id });
        Assert.Equal(HttpStatusCode.OK, switched.StatusCode);
        var session = await ReadSessionAsync(switched);
        Assert.Equal(tenantB.Session.ActiveOrganization.Id, session.Session.ActiveOrganization.Id);
        Assert.Equal([OrganizationRole.Psychologist], session.Session.ActiveOrganization.Roles);
        Assert.Equal(2, session.Session.Organizations.Count);

        var current = await _client.SendAsync(HttpMethod.Get, "/api/organizations/current", session.AccessToken);
        var currentBody = await current.Content.ReadFromJsonAsync<OrganizationSummaryDto>(Json, TestContext.Current.CancellationToken);
        Assert.Equal(tenantB.Session.ActiveOrganization.Id, currentBody?.Id);

        // O refresh token da organização anterior foi revogado na troca.
        var oldRefresh = await _client.SendAsync(HttpMethod.Post, "/api/auth/refresh", refreshCookie: tenantA.RefreshCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, oldRefresh.StatusCode);
    }

    [MySqlFact]
    public async Task Query_filter_returns_only_rows_of_the_active_organization()
    {
        var tenantA = await RegisterAsync(_client);
        var tenantB = await RegisterAsync(_client);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ct = TestContext.Current.CancellationToken;

        // Sem organização ativa, nenhuma linha tenant-owned é visível (falha segura).
        Assert.False(await db.OrganizationMemberships.AnyAsync(ct));
        Assert.False(await db.AuditLogs.AnyAsync(ct));

        SetTenant(scope.ServiceProvider, tenantA.Session.ActiveOrganization.Id, tenantA.Session.User.Id, Guid.NewGuid());

        var memberships = await db.OrganizationMemberships.Include(m => m.Roles).ToListAsync(ct);
        var membership = Assert.Single(memberships);
        Assert.Equal(tenantA.Session.ActiveOrganization.Id, membership.OrganizationId);
        Assert.All(membership.Roles, r => Assert.Equal(tenantA.Session.ActiveOrganization.Id, r.OrganizationId));

        var auditLogs = await db.AuditLogs.ToListAsync(ct);
        Assert.NotEmpty(auditLogs);
        Assert.All(auditLogs, a => Assert.Equal(tenantA.Session.ActiveOrganization.Id, a.OrganizationId));

        Assert.False(await db.OrganizationMemberships.AnyAsync(m => m.OrganizationId == tenantB.Session.ActiveOrganization.Id, ct));
    }

    [MySqlFact]
    public async Task Writing_into_another_organization_is_blocked()
    {
        var tenantA = await RegisterAsync(_client);
        var tenantB = await RegisterAsync(_client);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ct = TestContext.Current.CancellationToken;
        SetTenant(scope.ServiceProvider, tenantA.Session.ActiveOrganization.Id, tenantA.Session.User.Id, Guid.NewGuid());

        db.AuditLogs.Add(new AuditLog(tenantB.Session.ActiveOrganization.Id, tenantA.Session.User.Id, "test.cross-tenant", "Test", null, DateTime.UtcNow));

        await Assert.ThrowsAsync<TenantIsolationException>(() => db.SaveChangesAsync(ct));
    }

    [MySqlFact]
    public async Task Modifying_or_deleting_rows_of_another_organization_is_blocked()
    {
        var tenantA = await RegisterAsync(_client);
        var tenantB = await RegisterAsync(_client);
        var ct = TestContext.Current.CancellationToken;

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            SetTenant(scope.ServiceProvider, tenantA.Session.ActiveOrganization.Id, tenantA.Session.User.Id, Guid.NewGuid());

            // Mesmo contornando o filtro (ex.: bug com IgnoreQueryFilters), a gravação é barrada.
            var foreign = await db.OrganizationMemberships
                .IgnoreQueryFilters([AppDbContext.TenantFilter])
                .SingleAsync(m => m.OrganizationId == tenantB.Session.ActiveOrganization.Id, ct);
            foreign.Deactivate();
            await Assert.ThrowsAsync<TenantIsolationException>(() => db.SaveChangesAsync(ct));
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            SetTenant(scope.ServiceProvider, tenantA.Session.ActiveOrganization.Id, tenantA.Session.User.Id, Guid.NewGuid());

            var foreignLog = await db.AuditLogs
                .IgnoreQueryFilters([AppDbContext.TenantFilter])
                .FirstAsync(a => a.OrganizationId == tenantB.Session.ActiveOrganization.Id, ct);
            db.AuditLogs.Remove(foreignLog);
            await Assert.ThrowsAsync<TenantIsolationException>(() => db.SaveChangesAsync(ct));
        }

        // A organização B continua intacta.
        var me = await _client.SendAsync(HttpMethod.Get, "/api/auth/me", tenantB.AccessToken);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [MySqlFact]
    public async Task Writing_tenant_owned_data_without_active_organization_is_blocked()
    {
        var tenant = await RegisterAsync(_client);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.AuditLogs.Add(new AuditLog(tenant.Session.ActiveOrganization.Id, null, "test.no-tenant", "Test", null, DateTime.UtcNow));

        await Assert.ThrowsAsync<TenantIsolationException>(() => db.SaveChangesAsync(TestContext.Current.CancellationToken));
    }

    private static void SetTenant(IServiceProvider services, Guid organizationId, Guid userId, Guid membershipId) =>
        services.GetRequiredService<TenantContext>().Set(new TenantInfo(organizationId, userId, membershipId, new HashSet<OrganizationRole>()));

    private static async Task<Guid> FindMembershipIdAsync(IServiceProvider services, Guid userId, Guid organizationId) =>
        await services.GetRequiredService<AppDbContext>().OrganizationMemberships
            .IgnoreQueryFilters([AppDbContext.TenantFilter])
            .Where(m => m.UserId == userId && m.OrganizationId == organizationId)
            .Select(m => m.Id)
            .SingleAsync(TestContext.Current.CancellationToken);

    private async Task AddMembershipAsync(TestSession organizationOwner, Guid userId, OrganizationRole role)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var organizationId = organizationOwner.Session.ActiveOrganization.Id;
        SetTenant(scope.ServiceProvider, organizationId, organizationOwner.Session.User.Id, Guid.NewGuid());
        db.OrganizationMemberships.Add(new OrganizationMembership(organizationId, userId, [role], DateTime.UtcNow.AddSeconds(1)));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
}
