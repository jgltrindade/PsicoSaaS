using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Infrastructure.Identity;
using PsicoSaaS.Infrastructure.Persistence;
using PsicoSaaS.Infrastructure.Tenancy;

namespace PsicoSaaS.Infrastructure.Seeding;

/// <summary>
/// Dados de demonstração EXCLUSIVAMENTE fictícios, executados apenas em Development.
/// Duas organizações permitem demonstrar o isolamento entre tenants e a troca de organização.
/// </summary>
public sealed partial class DevelopmentDataSeeder(
    AppDbContext db,
    UserManager<ApplicationUser> userManager,
    TenantContext tenantContext,
    TimeProvider timeProvider,
    ILogger<DevelopmentDataSeeder> logger)
{
    /// <summary>Senha dos usuários de demonstração (somente Development; documentada no README).</summary>
    public const string DemoPassword = "PsicoDemo#2026";

    public const string IndividualOrganizationName = "Consultório Ana Ribeiro (Demo)";
    public const string ClinicOrganizationName = "Clínica Bem-Estar (Demo)";

    private static readonly DemoUser Ana = new("ana.ribeiro@demo.psicosaas.test", "Ana Ribeiro");
    private static readonly DemoUser Carla = new("carla.mendes@demo.psicosaas.test", "Carla Mendes");
    private static readonly DemoUser Bruno = new("bruno.costa@demo.psicosaas.test", "Bruno Costa");
    private static readonly DemoUser Marina = new("recepcao@demo.psicosaas.test", "Marina Lopes");
    private static readonly DemoUser Rafael = new("financeiro@demo.psicosaas.test", "Rafael Souza");

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        var pending = await db.Database.GetPendingMigrationsAsync(cancellationToken);
        if (pending.Any())
        {
            LogPendingMigrations(logger);
            return;
        }

        if (await userManager.FindByEmailAsync(Ana.Email) is null)
        {
            await SeedOrganizationsAsync(cancellationToken);
        }

        await SeedPatientsAsync(cancellationToken);
        await SeedAppointmentsAsync(cancellationToken);
        await SeedChargesAsync(cancellationToken);
        await SeedPaymentInstructionsAsync(cancellationToken);
        await SeedUnitsAsync(cancellationToken);
        tenantContext.Clear();
    }

    /// <summary>
    /// Consultas fictícias em torno da data atual (horário de São Paulo), apenas se as organizações
    /// de demonstração ainda não tiverem nenhuma. Respeita vínculos e não cria sobreposição.
    /// </summary>
    private async Task SeedAppointmentsAsync(CancellationToken cancellationToken)
    {
        var organizations = await db.Organizations
            .Where(o => o.Name == IndividualOrganizationName || o.Name == ClinicOrganizationName)
            .ToDictionaryAsync(o => o.Name, o => o.Id, cancellationToken);
        if (organizations.Count != 2)
        {
            return;
        }

        var hasAppointments = await db.Appointments
            .IgnoreQueryFilters([AppDbContext.TenantFilter])
            .AnyAsync(a => organizations.Values.Contains(a.OrganizationId), cancellationToken);
        if (hasAppointments)
        {
            return;
        }

        var patients = await db.Patients
            .IgnoreQueryFilters([AppDbContext.TenantFilter])
            .Where(p => organizations.Values.Contains(p.OrganizationId))
            .ToDictionaryAsync(p => p.FullName, p => p.Id, cancellationToken);
        var anaId = (await userManager.FindByEmailAsync(Ana.Email))!.Id;
        var brunoId = (await userManager.FindByEmailAsync(Bruno.Email))!.Id;

        var saoPaulo = TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo");
        var now = timeProvider.GetUtcNow();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, saoPaulo).DateTime);
        DateTime At(int dayOffset, int hour) =>
            TimeZoneInfo.ConvertTimeToUtc(today.AddDays(dayOffset).ToDateTime(new TimeOnly(hour, 0)), saoPaulo);

        var individualId = organizations[IndividualOrganizationName];
        tenantContext.Set(new TenantInfo(individualId, anaId, Guid.Empty, new HashSet<OrganizationRole>()));
        AddAppointment(individualId, patients["Mariana Alves"], anaId, At(-1, 9), AppointmentModality.InPerson, 200m, AppointmentStatus.Completed);
        AddAppointment(individualId, patients["Mariana Alves"], anaId, At(1, 9), AppointmentModality.InPerson, 200m, AppointmentStatus.Confirmed);
        AddAppointment(individualId, patients["Pedro Henrique Lima"], anaId, At(1, 10), AppointmentModality.InPerson, 200m, AppointmentStatus.Scheduled);
        AddAppointment(individualId, patients["Sofia Martins"], anaId, At(3, 15), AppointmentModality.Online, 180m, AppointmentStatus.Scheduled);
        await db.SaveChangesAsync(cancellationToken);

        var clinicId = organizations[ClinicOrganizationName];
        tenantContext.Set(new TenantInfo(clinicId, brunoId, Guid.Empty, new HashSet<OrganizationRole>()));
        AddAppointment(clinicId, patients["João Pereira"], brunoId, At(-1, 10), AppointmentModality.InPerson, 250m, AppointmentStatus.Completed);
        AddAppointment(clinicId, patients["Camila Rocha"], brunoId, At(1, 14), AppointmentModality.Online, 250m, AppointmentStatus.Scheduled);
        AddAppointment(clinicId, patients["João Pereira"], brunoId, At(2, 9), AppointmentModality.InPerson, 250m, AppointmentStatus.Confirmed);
        AddAppointment(clinicId, patients["Rodrigo Nunes"], anaId, At(1, 16), AppointmentModality.InPerson, 230m, AppointmentStatus.Scheduled);
        await db.SaveChangesAsync(cancellationToken);

        LogAppointmentsSeeded(logger);

        void AddAppointment(Guid organizationId, Guid patientId, Guid professionalId, DateTime startsAtUtc, AppointmentModality modality, decimal price, AppointmentStatus status)
        {
            var nowUtc = now.UtcDateTime;
            var appointment = new Appointment(organizationId, patientId, professionalId,
                new AppointmentSchedule(professionalId, startsAtUtc, 50, modality, price, null), nowUtc);

            if (status == AppointmentStatus.Confirmed)
            {
                appointment.Confirm(nowUtc);
            }
            else if (status == AppointmentStatus.Completed)
            {
                appointment.Complete(nowUtc);
            }

            db.Appointments.Add(appointment);
        }
    }

    private async Task SeedOrganizationsAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var ana = await CreateUserAsync(Ana, now);
        var carla = await CreateUserAsync(Carla, now);
        var bruno = await CreateUserAsync(Bruno, now);
        var marina = await CreateUserAsync(Marina, now);
        var rafael = await CreateUserAsync(Rafael, now);

        // Organização A: consultório individual.
        var individual = new Organization(IndividualOrganizationName, OrganizationType.Individual, now);
        db.Organizations.Add(individual);
        await AddMembershipsAsync(individual, now, cancellationToken,
            (ana, [OrganizationRole.Owner, OrganizationRole.Psychologist]));

        // Organização B: clínica com papéis distintos. Ana também atende nela (troca de organização).
        var clinic = new Organization(ClinicOrganizationName, OrganizationType.Clinic, now);
        db.Organizations.Add(clinic);
        await AddMembershipsAsync(clinic, now, cancellationToken,
            (carla, [OrganizationRole.Owner, OrganizationRole.ClinicAdmin]),
            (bruno, [OrganizationRole.Psychologist]),
            (ana, [OrganizationRole.Psychologist]),
            (marina, [OrganizationRole.Receptionist]),
            (rafael, [OrganizationRole.Financial]));

        await transaction.CommitAsync(cancellationToken);
        LogSeeded(logger);
    }

    /// <summary>Pacientes fictícios (sem CPF) para as duas organizações, apenas se ainda não houver nenhum.</summary>
    private async Task SeedPatientsAsync(CancellationToken cancellationToken)
    {
        var organizations = await db.Organizations
            .Where(o => o.Name == IndividualOrganizationName || o.Name == ClinicOrganizationName)
            .ToDictionaryAsync(o => o.Name, o => o.Id, cancellationToken);
        if (organizations.Count != 2)
        {
            return;
        }

        var hasPatients = await db.Patients
            .IgnoreQueryFilters([AppDbContext.TenantFilter])
            .AnyAsync(p => organizations.Values.Contains(p.OrganizationId), cancellationToken);
        if (hasPatients)
        {
            return;
        }

        var anaId = (await userManager.FindByEmailAsync(Ana.Email))!.Id;
        var brunoId = (await userManager.FindByEmailAsync(Bruno.Email))!.Id;
        var now = timeProvider.GetUtcNow().UtcDateTime;

        AddPatients(organizations[IndividualOrganizationName], anaId, now,
            ("Mariana Alves", "11987650001", new DateOnly(1991, 3, 14), anaId),
            ("Pedro Henrique Lima", "11987650002", new DateOnly(1985, 9, 2), anaId),
            ("Sofia Martins", "11987650003", null, anaId));
        await db.SaveChangesAsync(cancellationToken);

        AddPatients(organizations[ClinicOrganizationName], brunoId, now,
            ("João Pereira", "21987650004", new DateOnly(1978, 1, 23), brunoId),
            ("Camila Rocha", "21987650005", new DateOnly(2001, 7, 30), brunoId),
            ("Rodrigo Nunes", "21987650006", null, anaId),
            ("Beatriz Gomes", "21987650007", new DateOnly(1995, 11, 5), null));
        await db.SaveChangesAsync(cancellationToken);

        LogPatientsSeeded(logger);
    }

    private void AddPatients(Guid organizationId, Guid actingUserId, DateTime now, params (string Name, string Phone, DateOnly? BirthDate, Guid? ProfessionalId)[] patients)
    {
        tenantContext.Set(new TenantInfo(organizationId, actingUserId, Guid.Empty, new HashSet<OrganizationRole>()));
        foreach (var (name, phone, birthDate, professionalId) in patients)
        {
            var email = $"{name.Split(' ')[0].ToLowerInvariant()}@exemplo.test";
            var patient = new Patient(organizationId, new PatientData(name, birthDate, phone, email, null, null, null, "Dados fictícios de demonstração."), now);
            db.Patients.Add(patient);
            if (professionalId is { } id)
            {
                db.PatientProfessionalAssignments.Add(new PatientProfessionalAssignment(organizationId, patient.Id, id, now));
            }
        }
    }

    private async Task<ApplicationUser> CreateUserAsync(DemoUser demo, DateTime now)
    {
        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = demo.Email,
            Email = demo.Email,
            EmailConfirmed = true,
            FullName = demo.FullName,
            CreatedAtUtc = now,
        };

        var result = await userManager.CreateAsync(user, DemoPassword);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("Falha ao criar usuário de demonstração: "
                + string.Join(" ", result.Errors.Select(e => e.Description)));
        }

        return user;
    }

    private async Task AddMembershipsAsync(
        Organization organization,
        DateTime now,
        CancellationToken cancellationToken,
        params (ApplicationUser User, OrganizationRole[] Roles)[] members)
    {
        // Escritas tenant-owned exigem organização ativa; o seed a define explicitamente.
        var owner = members[0];
        var ownerMembership = new OrganizationMembership(organization.Id, owner.User.Id, owner.Roles, now);
        tenantContext.Set(new TenantInfo(organization.Id, owner.User.Id, ownerMembership.Id, owner.Roles.ToHashSet()));

        db.OrganizationMemberships.Add(ownerMembership);
        foreach (var (user, roles) in members.Skip(1))
        {
            db.OrganizationMemberships.Add(new OrganizationMembership(organization.Id, user.Id, roles, now));
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    [LoggerMessage(EventId = 9001, Level = LogLevel.Warning,
        Message = "Seed de desenvolvimento ignorado: há migrations pendentes. Execute 'dotnet ef database update'.")]
    private static partial void LogPendingMigrations(ILogger logger);

    [LoggerMessage(EventId = 9002, Level = LogLevel.Information,
        Message = "Seed de desenvolvimento aplicado (dados fictícios).")]
    private static partial void LogSeeded(ILogger logger);

    [LoggerMessage(EventId = 9003, Level = LogLevel.Information,
        Message = "Pacientes fictícios de demonstração adicionados.")]
    private static partial void LogPatientsSeeded(ILogger logger);

    /// <summary>
    /// Cobranças fictícias para as consultas concluídas do seed: uma paga integralmente (consultório)
    /// e uma parcialmente paga (clínica). Só roda se as organizações de demonstração não tiverem cobranças.
    /// </summary>
    private async Task SeedChargesAsync(CancellationToken cancellationToken)
    {
        var organizations = await db.Organizations
            .Where(o => o.Name == IndividualOrganizationName || o.Name == ClinicOrganizationName)
            .ToDictionaryAsync(o => o.Name, o => o.Id, cancellationToken);
        if (organizations.Count != 2
            || await db.Charges.IgnoreQueryFilters([AppDbContext.TenantFilter]).AnyAsync(c => organizations.Values.Contains(c.OrganizationId), cancellationToken))
        {
            return;
        }

        var completed = await db.Appointments
            .IgnoreQueryFilters([AppDbContext.TenantFilter])
            .Where(a => organizations.Values.Contains(a.OrganizationId) && a.Status == AppointmentStatus.Completed)
            .ToListAsync(cancellationToken);
        var ownerByOrganization = new Dictionary<Guid, Guid>
        {
            [organizations[IndividualOrganizationName]] = (await userManager.FindByEmailAsync(Ana.Email))!.Id,
            [organizations[ClinicOrganizationName]] = (await userManager.FindByEmailAsync(Carla.Email))!.Id,
        };

        var now = timeProvider.GetUtcNow().UtcDateTime;
        foreach (var appointment in completed)
        {
            var actor = ownerByOrganization[appointment.OrganizationId];
            tenantContext.Set(new TenantInfo(appointment.OrganizationId, actor, Guid.Empty, new HashSet<OrganizationRole>()));

            var dueDate = BusinessCalendar.ToLocalDate(appointment.StartsAtUtc);
            var charge = new Charge(appointment.OrganizationId, appointment.Id, appointment.PatientId, appointment.Price, dueDate,
                $"Consulta de {dueDate:dd/MM/yyyy}", actor, now);
            var isIndividual = appointment.OrganizationId == organizations[IndividualOrganizationName];
            var payment = charge.RegisterPayment(isIndividual ? charge.Amount : 100m, PaymentMethod.Pix, dueDate, null, actor, now);

            db.Charges.Add(charge);
            db.Payments.Add(payment);
            await db.SaveChangesAsync(cancellationToken);
        }

        LogChargesSeeded(logger);
    }

    /// <summary>Instruções de pagamento fictícias (usadas no lembrete por WhatsApp), só se ainda vazias.</summary>
    private async Task SeedPaymentInstructionsAsync(CancellationToken cancellationToken)
    {
        var organizations = await db.Organizations
            .Where(o => (o.Name == IndividualOrganizationName || o.Name == ClinicOrganizationName) && o.PaymentInstructions == null)
            .ToListAsync(cancellationToken);

        foreach (var organization in organizations)
        {
            organization.UpdateSettings(organization.Name, "Pagamento via PIX (chave fictícia de demonstração): pix@exemplo.test.");
        }

        if (organizations.Count > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    /// <summary>Unidades fictícias da clínica de demonstração, só se ela ainda não tiver nenhuma.</summary>
    private async Task SeedUnitsAsync(CancellationToken cancellationToken)
    {
        var clinicId = await db.Organizations
            .Where(o => o.Name == ClinicOrganizationName)
            .Select(o => (Guid?)o.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (clinicId is null)
        {
            return;
        }

        var hasUnits = await db.OrganizationUnits
            .IgnoreQueryFilters([AppDbContext.TenantFilter])
            .AnyAsync(u => u.OrganizationId == clinicId, cancellationToken);
        if (hasUnits)
        {
            return;
        }

        tenantContext.Set(new TenantInfo(clinicId.Value, Guid.Empty, Guid.Empty, new HashSet<OrganizationRole>()));
        db.OrganizationUnits.Add(new OrganizationUnit(clinicId.Value, "Unidade Centro", "Rua Fictícia das Flores, 100 - Centro, São Paulo/SP"));
        db.OrganizationUnits.Add(new OrganizationUnit(clinicId.Value, "Unidade Jardins", "Avenida Exemplo, 2000 - Jardins, São Paulo/SP"));
        await db.SaveChangesAsync(cancellationToken);
    }

    [LoggerMessage(EventId = 9005, Level = LogLevel.Information,
        Message = "Cobranças fictícias de demonstração adicionadas.")]
    private static partial void LogChargesSeeded(ILogger logger);

    [LoggerMessage(EventId = 9004, Level = LogLevel.Information,
        Message = "Consultas fictícias de demonstração adicionadas.")]
    private static partial void LogAppointmentsSeeded(ILogger logger);

    private sealed record DemoUser(string Email, string FullName);
}
