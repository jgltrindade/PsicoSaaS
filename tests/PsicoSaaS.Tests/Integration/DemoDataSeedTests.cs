using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Clinical;
using PsicoSaaS.Application.Patients;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Infrastructure.Identity;
using PsicoSaaS.Infrastructure.Persistence;
using PsicoSaaS.Infrastructure.Seeding.Demo;
using PsicoSaaS.Tests.Integration.Infrastructure;
using static PsicoSaaS.Tests.Integration.Infrastructure.ApiTestClient;

namespace PsicoSaaS.Tests.Integration;

/// <summary>
/// Massa de demonstração (ADR-035) gravada no MySQL de testes: idempotência, integridade entre
/// organizações, criptografia do prontuário, isolamento pela API e remoção restrita à demonstração.
/// Cada teste chama o seed (idempotente) antes de usar os dados.
/// </summary>
[Collection(MySqlTestGroup.Name)]
public sealed class DemoDataSeedTests(PsicoSaaSApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateApiClient();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [MySqlFact]
    public async Task Seed_e_idempotente_e_respeita_os_volumes()
    {
        await SeedAsync();
        var before = await WithSeederAsync(s => s.CountAsync(Ct));

        var again = await SeedAsync();

        Assert.False(again.Blocked);
        Assert.Empty(again.Created);
        Assert.Equal(DemoDataSeeder.OrganizationNames, again.Skipped);
        Assert.Equal(0, again.UsersCreated);
        Assert.Equal(before, again.Organizations);

        Assert.Equal(10, before.Count);
        Assert.InRange(before.Sum(o => o.Patients), 500, 700);
        Assert.InRange(before.Sum(o => o.Appointments), 1500, 2500);
        Assert.InRange(before.Sum(o => o.ClinicalRecords), 700, 1000);
        Assert.InRange(before.Sum(o => o.Charges), 900, 1400);
        Assert.InRange(before.Sum(o => o.Payments), 700, 1100);
        Assert.InRange(before.Sum(o => o.Invitations), 15, 30);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var demoUsers = await db.Users.Where(u => u.Email!.EndsWith("@" + DemoCatalog.UserEmailDomain) && CatalogEmails.Contains(u.Email)).ToListAsync(Ct);
        Assert.InRange(demoUsers.Count, 35, 50);
        Assert.All(demoUsers, u => Assert.False(string.IsNullOrEmpty(u.PasswordHash)));
        Assert.All(demoUsers, u => Assert.DoesNotContain(DemoDataSeeder.Password, u.PasswordHash!, StringComparison.Ordinal));

        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<ApplicationUser>>();
        Assert.Equal(PasswordVerificationResult.Success, hasher.VerifyHashedPassword(demoUsers[0], demoUsers[0].PasswordHash!, DemoDataSeeder.Password));
    }

    [MySqlFact]
    public async Task Relacionamentos_ficam_dentro_da_organizacao_e_a_agenda_nao_se_sobrepoe()
    {
        await SeedAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ids = await DemoOrganizationIdsAsync(db);

        var appointments = await All<Appointment>(db).Where(a => ids.Contains(a.OrganizationId)).ToListAsync(Ct);
        var patients = await All<Patient>(db).Where(p => ids.Contains(p.OrganizationId)).ToDictionaryAsync(p => p.Id, Ct);
        var memberships = await All<OrganizationMembership>(db).Include(m => m.Roles).Where(m => ids.Contains(m.OrganizationId)).ToListAsync(Ct);
        var assignments = await All<PatientProfessionalAssignment>(db).Where(a => ids.Contains(a.OrganizationId)).ToListAsync(Ct);
        var charges = await All<Charge>(db).Where(c => ids.Contains(c.OrganizationId)).ToListAsync(Ct);
        var payments = await All<Payment>(db).Where(p => ids.Contains(p.OrganizationId)).ToListAsync(Ct);
        var records = await All<ClinicalRecord>(db).Where(r => ids.Contains(r.OrganizationId)).ToListAsync(Ct);
        var appointmentById = appointments.ToDictionary(a => a.Id);
        bool IsPsychologist(Guid organizationId, Guid userId) =>
            memberships.Any(m => m.OrganizationId == organizationId && m.UserId == userId && m.HasRole(OrganizationRole.Psychologist));

        Assert.All(appointments, a =>
        {
            Assert.Equal(a.OrganizationId, patients[a.PatientId].OrganizationId);
            Assert.True(IsPsychologist(a.OrganizationId, a.ProfessionalUserId));
            Assert.Contains(assignments, s => s.OrganizationId == a.OrganizationId && s.PatientId == a.PatientId && s.ProfessionalUserId == a.ProfessionalUserId);
        });
        Assert.All(assignments, a => Assert.Equal(a.OrganizationId, patients[a.PatientId].OrganizationId));

        Assert.All(charges, c =>
        {
            var appointment = appointmentById[c.AppointmentId];
            Assert.Equal(c.OrganizationId, appointment.OrganizationId);
            Assert.Equal(c.PatientId, appointment.PatientId);
            Assert.Equal(c.PaidAmount, payments.Where(p => p.ChargeId == c.Id).Sum(p => p.Amount));
            Assert.True(c.PaidAmount <= c.Amount);
            Assert.True(appointment.Status != AppointmentStatus.Cancelled || c.Status is ChargeStatus.Cancelled or ChargeStatus.Refunded);
        });
        Assert.All(payments, p => Assert.Equal(p.OrganizationId, charges.Single(c => c.Id == p.ChargeId).OrganizationId));

        Assert.All(records, r =>
        {
            Assert.Equal(r.OrganizationId, patients[r.PatientId].OrganizationId);
            Assert.True(IsPsychologist(r.OrganizationId, r.AuthorUserId));
            if (r.AppointmentId is { } appointmentId)
            {
                var appointment = appointmentById[appointmentId];
                Assert.Equal(r.OrganizationId, appointment.OrganizationId);
                Assert.Equal(r.PatientId, appointment.PatientId);
                Assert.Equal(r.AuthorUserId, appointment.ProfessionalUserId);
                Assert.Equal(AppointmentStatus.Completed, appointment.Status);
            }
        });

        // Agenda de cada profissional (inclusive quem atende em duas organizações), só com status que ocupam horário.
        var blocking = appointments.Where(a => Appointment.BlockingStatuses.Contains(a.Status)).GroupBy(a => a.ProfessionalUserId);
        Assert.All(blocking, g =>
        {
            var ordered = g.OrderBy(a => a.StartsAtUtc).ToList();
            for (var i = 1; i < ordered.Count; i++)
            {
                Assert.True(ordered[i].StartsAtUtc >= ordered[i - 1].EndsAtUtc);
            }
        });
        Assert.Contains(memberships.GroupBy(m => m.UserId), g => g.Count() == 2);
    }

    [MySqlFact]
    public async Task Prontuario_fica_criptografado_com_o_servico_da_aplicacao()
    {
        await SeedAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var protector = scope.ServiceProvider.GetRequiredService<IClinicalDataProtector>();
        var ids = await DemoOrganizationIdsAsync(db);

        var records = await All<ClinicalRecord>(db).Where(r => ids.Contains(r.OrganizationId)).ToListAsync(Ct);
        var addenda = await All<ClinicalRecordAddendum>(db).Where(a => ids.Contains(a.OrganizationId)).ToListAsync(Ct);
        Assert.NotEmpty(addenda);

        string[] plainMarkers = ["Sessão", "Paciente", "Combinado", "Primeira"];
        Assert.All(records, r =>
        {
            Assert.DoesNotContain(plainMarkers, m => r.ContentProtected.Contains(m, StringComparison.Ordinal));
            var text = protector.UnprotectText(r.ContentProtected);
            Assert.Matches("^(Sessão|Primeira sessão|Registro avulso)", text);
            if (r.NextSessionNotesProtected is { } next)
            {
                Assert.False(string.IsNullOrWhiteSpace(protector.UnprotectText(next)));
            }
        });
        Assert.All(addenda, a => Assert.StartsWith("Complemento", protector.UnprotectText(a.ContentProtected), StringComparison.Ordinal));
    }

    [MySqlFact]
    public async Task Usuarios_de_uma_organizacao_nao_acessam_dados_de_outra()
    {
        await SeedAsync();
        Guid helenaOrg, helenaPatient, helenaAppointment, helenaCharge, helenaRecord;
        Guid vidaPlenaOrg, larissaRecord, larissaPatient, otherPatientInVidaPlena;
        int equilibrioPatients;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var orgs = await db.Organizations.Where(o => DemoDataSeeder.OrganizationNames.Contains(o.Name)).ToDictionaryAsync(o => o.Name, o => o.Id, Ct);
            helenaOrg = orgs["Consultório Helena Duarte (Demo)"];
            vidaPlenaOrg = orgs["Centro Integrado Vida Plena (Demo)"];
            helenaPatient = await All<Patient>(db).Where(p => p.OrganizationId == helenaOrg).Select(p => p.Id).FirstAsync(Ct);
            helenaAppointment = await All<Appointment>(db).Where(a => a.OrganizationId == helenaOrg).Select(a => a.Id).FirstAsync(Ct);
            helenaCharge = await All<Charge>(db).Where(c => c.OrganizationId == helenaOrg).Select(c => c.Id).FirstAsync(Ct);
            helenaRecord = await All<ClinicalRecord>(db).Where(r => r.OrganizationId == helenaOrg).Select(r => r.Id).FirstAsync(Ct);
            equilibrioPatients = await All<Patient>(db).CountAsync(p => p.OrganizationId == orgs["Instituto Equilíbrio (Demo)"], Ct);

            var larissa = await db.Users.Where(u => u.Email == DemoCatalog.EmailFor("Larissa Cordeiro")).Select(u => u.Id).SingleAsync(Ct);
            var larissaPatients = All<PatientProfessionalAssignment>(db).Where(a => a.ProfessionalUserId == larissa && a.IsActive).Select(a => a.PatientId);
            var record = await All<ClinicalRecord>(db)
                .Where(r => r.OrganizationId == vidaPlenaOrg && r.AuthorUserId == larissa && r.Status == ClinicalRecordStatus.Finalized && larissaPatients.Contains(r.PatientId))
                .FirstAsync(Ct);
            larissaRecord = record.Id;
            larissaPatient = record.PatientId;
            otherPatientInVidaPlena = await All<Patient>(db)
                .Where(p => p.OrganizationId == vidaPlenaOrg && !All<PatientProfessionalAssignment>(db).Any(a => a.PatientId == p.Id && a.ProfessionalUserId == larissa))
                .Where(p => All<ClinicalRecord>(db).Any(r => r.PatientId == p.Id && r.Status == ClinicalRecordStatus.Finalized))
                .Select(p => p.Id)
                .FirstAsync(Ct);
        }

        var psychologist = await LoginDemoAsync("Larissa Cordeiro");
        var financial = await LoginDemoAsync("Mauro Peixoto");
        var receptionist = await LoginDemoAsync("Priscila Antunes");
        Assert.Equal(vidaPlenaOrg, psychologist.Session.ActiveOrganization.Id);

        // Outra organização: tudo responde como inexistente.
        Assert.Equal(HttpStatusCode.NotFound, await GetStatusAsync($"/api/patients/{helenaPatient}", psychologist));
        Assert.Equal(HttpStatusCode.NotFound, await GetStatusAsync($"/api/appointments/{helenaAppointment}", psychologist));
        Assert.Equal(HttpStatusCode.NotFound, await GetStatusAsync($"/api/clinical-records/{helenaRecord}", psychologist));
        Assert.Equal(HttpStatusCode.NotFound, await GetStatusAsync($"/api/patients/{helenaPatient}/clinical-records", psychologist));
        Assert.Equal(HttpStatusCode.NotFound, await GetStatusAsync($"/api/charges/{helenaCharge}", financial));
        Assert.Equal(HttpStatusCode.NotFound, await GetStatusAsync($"/api/patients/{helenaPatient}", receptionist));

        var switchResponse = await _client.SendAsync(HttpMethod.Post, "/api/organizations/switch", psychologist.AccessToken, body: new { organizationId = helenaOrg });
        Assert.Equal(HttpStatusCode.NotFound, switchResponse.StatusCode);

        // A recepção vê exatamente os pacientes da própria organização.
        var summary = await _client.SendAsync(HttpMethod.Get, "/api/patients/summary", receptionist.AccessToken);
        Assert.Equal(HttpStatusCode.OK, summary.StatusCode);
        Assert.Equal(equilibrioPatients, (await summary.Content.ReadFromJsonAsync<PatientSummaryDto>(Json, Ct))!.Total);

        // Mesma organização: prontuário só com vínculo; papéis administrativos não têm acesso clínico.
        Assert.Equal(HttpStatusCode.NotFound, await GetStatusAsync($"/api/patients/{otherPatientInVidaPlena}/clinical-records", psychologist));
        var reception = await LoginDemoAsync("Elaine Batista");
        Assert.Equal(HttpStatusCode.Forbidden, await GetStatusAsync($"/api/clinical-records/{larissaRecord}", reception));

        var own = await _client.SendAsync(HttpMethod.Get, $"/api/clinical-records/{larissaRecord}", psychologist.AccessToken);
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        var dto = await own.Content.ReadFromJsonAsync<ClinicalRecordDto>(Json, Ct);
        Assert.Equal(larissaPatient, dto!.PatientId);
        Assert.Matches("^(Sessão|Primeira sessão|Registro avulso)", dto.Content);

        // Quem atende em duas organizações enxerga as duas na sessão (e troca entre elas).
        var isabela = await LoginDemoAsync("Isabela Teixeira");
        Assert.Equal(2, isabela.Session.Organizations.Count);
    }

    [MySqlFact]
    public async Task Remocao_apaga_so_a_massa_de_demonstracao()
    {
        await SeedAsync();
        var outsider = await RegisterAsync(_client);
        Guid guardedOrg;
        Guid foreignMembership;

        // Uma organização do catálogo com um membro de fora da demonstração deixa de ser removível.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            guardedOrg = await db.Organizations.Where(o => o.Name == "Clínica Recomeço (Demo)").Select(o => o.Id).SingleAsync(Ct);
            var tenant = scope.ServiceProvider.GetRequiredService<PsicoSaaS.Infrastructure.Tenancy.TenantContext>();
            tenant.Set(new TenantInfo(guardedOrg, Guid.Empty, Guid.Empty, new HashSet<OrganizationRole>()));
            var membership = new OrganizationMembership(guardedOrg, outsider.Session.User.Id, [OrganizationRole.Receptionist], DateTime.UtcNow);
            db.OrganizationMemberships.Add(membership);
            await db.SaveChangesAsync(Ct);
            foreignMembership = membership.Id;
        }

        try
        {
            var preview = await WithSeederAsync(s => s.PreviewResetAsync(Ct));
            Assert.Equal(9, preview.Count);
            Assert.DoesNotContain(preview, p => p.Name == "Clínica Recomeço (Demo)");

            var result = await WithSeederAsync(s => s.ResetAsync(Ct));
            Assert.Equal(9, result.RemovedOrganizations.Count);

            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var remaining = await db.Organizations.Where(o => DemoDataSeeder.OrganizationNames.Contains(o.Name)).Select(o => o.Name).ToListAsync(Ct);
            Assert.Equal(["Clínica Recomeço (Demo)"], remaining);
            Assert.True(await db.Organizations.AnyAsync(o => o.Id == outsider.Session.ActiveOrganization.Id, Ct));
            Assert.True(await db.Users.AnyAsync(u => u.Id == outsider.Session.User.Id, Ct));
            Assert.True(await db.Users.AnyAsync(u => u.Email == DemoCatalog.EmailFor("Renata Siqueira"), Ct));
            Assert.False(await db.Users.AnyAsync(u => u.Email == DemoCatalog.EmailFor("Helena Duarte"), Ct));
            Assert.Equal(0, await All<Patient>(db).CountAsync(p => !db.Organizations.Any(o => o.Id == p.OrganizationId), Ct));
        }
        finally
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await All<OrganizationMembershipRole>(db).Where(r => r.MembershipId == foreignMembership).ExecuteDeleteAsync(Ct);
            await All<OrganizationMembership>(db).Where(m => m.Id == foreignMembership).ExecuteDeleteAsync(Ct);
        }

        // Recriar depois da remoção volta ao estado completo (as demais organizações são criadas de novo).
        var recreated = await SeedAsync();
        Assert.Equal(9, recreated.Created.Count);
        Assert.Equal(10, recreated.Organizations.Count);
    }

    private static readonly string[] CatalogEmails =
        DemoCatalog.Organizations.SelectMany(o => o.Members).Select(m => m.Email).Distinct().ToArray();

    private Task<DemoSeedResult> SeedAsync() => WithSeederAsync(s => s.SeedAsync(Ct));

    private async Task<T> WithSeederAsync<T>(Func<DemoDataSeeder, Task<T>> action)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<DemoDataSeeder>());
    }

    private static Task<List<Guid>> DemoOrganizationIdsAsync(AppDbContext db) =>
        db.Organizations.Where(o => DemoDataSeeder.OrganizationNames.Contains(o.Name)).Select(o => o.Id).ToListAsync(Ct);

    private static IQueryable<T> All<T>(AppDbContext db)
        where T : class => db.Set<T>().IgnoreQueryFilters([AppDbContext.TenantFilter]);

    private async Task<TestSession> LoginDemoAsync(string fullName)
    {
        var response = await LoginAsync(_client, DemoCatalog.EmailFor(fullName), DemoDataSeeder.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadSessionAsync(response);
    }

    private async Task<HttpStatusCode> GetStatusAsync(string url, TestSession session) =>
        (await _client.SendAsync(HttpMethod.Get, url, session.AccessToken)).StatusCode;
}
