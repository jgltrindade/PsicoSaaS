using Microsoft.EntityFrameworkCore;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Authorization;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Application.Patients;
using PsicoSaaS.Domain.Common;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Domain.Exceptions;
using PsicoSaaS.Infrastructure.Appointments;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Infrastructure.Patients;

/// <summary>
/// Cadastro administrativo de pacientes. O filtro global já restringe à organização ativa;
/// aqui se aplica a segunda camada: psicólogo sem papel administrativo só enxerga pacientes
/// vinculados a ele. Paciente fora do escopo responde 404 (não revela existência).
/// </summary>
public sealed class PatientService(
    AppDbContext db,
    ITenantContext tenantContext,
    IAuditLogger auditLogger,
    TimeProvider timeProvider) : IPatientService
{
    private const string PatientNotFound = "Paciente não encontrado.";
    private const int NewPatientDays = 30;
    private const int LongWithoutVisitDays = 30;
    private const int MissedLookbackDays = 60;

    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<PagedResult<PatientListItemDto>> ListAsync(PatientListQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var (page, pageSize) = Paging.Normalize(query.Page, query.PageSize);
        var tenant = tenantContext.Required;
        var window = ListWindow.From(timeProvider);
        var appointments = db.Appointments.VisibleTo(tenant);
        var upcoming = Upcoming(appointments, window.NowUtc);

        var patients = VisiblePatients();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            var digits = BrazilianFormats.Digits(term);
            patients = digits.Length >= 3
                ? patients.Where(p => p.FullName.Contains(term) || p.Phone.Contains(digits))
                : patients.Where(p => p.FullName.Contains(term));
        }

        if (query.Status is { } status)
        {
            patients = patients.Where(p => p.Status == status);
        }

        if (query.ProfessionalUserId is { } professionalUserId)
        {
            patients = patients.Where(p => p.Assignments.Any(a => a.IsActive && a.ProfessionalUserId == professionalUserId));
        }
        else if (query.Unassigned == true)
        {
            patients = patients.Where(p => !p.Assignments.Any(a => a.IsActive));
        }

        if (query.Filter is { } filter)
        {
            if (filter == PatientListFilter.Overdue && !AccessRules.CanManageFinance(tenant))
            {
                throw new ForbiddenAccessException("Seu papel não permite consultar cobranças.");
            }

            patients = ApplyFilter(patients, filter, upcoming, window);
        }

        var total = await patients.CountAsync(cancellationToken);
        var rows = await Sort(patients, query.Sort, appointments, upcoming)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(p => new PatientRow(p.Id, p.FullName, p.Phone, p.Email, p.Status, p.CreatedAtUtc))
            .ToListAsync(cancellationToken);

        var items = await DescribeAsync(rows, tenant, appointments, window, cancellationToken);
        return new PagedResult<PatientListItemDto>(items, page, pageSize, total);
    }

    public async Task<PatientSummaryDto> GetSummaryAsync(Guid? professionalUserId, CancellationToken cancellationToken)
    {
        var tenant = tenantContext.Required;
        var window = ListWindow.From(timeProvider);
        var appointments = db.Appointments.VisibleTo(tenant);
        var upcoming = Upcoming(appointments, window.NowUtc);

        var patients = VisiblePatients();
        if (professionalUserId is { } id)
        {
            patients = patients.Where(p => p.Assignments.Any(a => a.IsActive && a.ProfessionalUserId == id));
        }

        var total = await patients.CountAsync(cancellationToken);
        var active = await patients.CountAsync(p => p.Status == PatientStatus.Active, cancellationToken);
        var today = await ApplyFilter(patients, PatientListFilter.Today, upcoming, window).CountAsync(cancellationToken);
        var next7Days = await ApplyFilter(patients, PatientListFilter.Next7Days, upcoming, window).CountAsync(cancellationToken);
        var noReturn = ApplyFilter(patients, PatientListFilter.NoReturn, upcoming, window);
        var noReturnCount = await noReturn.CountAsync(cancellationToken);

        var longAgo = window.NowUtc.AddDays(-LongWithoutVisitDays);
        var noReturnLong = await noReturn.CountAsync(
            p => p.CreatedAtUtc < longAgo
                && !appointments.Any(a => a.PatientId == p.Id && a.Status == AppointmentStatus.Completed && a.StartsAtUtc >= longAgo),
            cancellationToken);
        var newPatients = await ApplyFilter(patients, PatientListFilter.New, upcoming, window).CountAsync(cancellationToken);
        var noProfessional = await patients.CountAsync(p => p.Status == PatientStatus.Active && !p.Assignments.Any(a => a.IsActive), cancellationToken);

        int? overdue = null;
        decimal? overdueAmount = null;
        if (AccessRules.CanManageFinance(tenant))
        {
            var businessToday = window.Today;
            var overdueCharges = db.Charges.Where(c =>
                (c.Status == ChargeStatus.Pending || c.Status == ChargeStatus.PartiallyPaid)
                && c.DueDate < businessToday
                && patients.Any(p => p.Id == c.PatientId));
            overdue = await overdueCharges.Select(c => c.PatientId).Distinct().CountAsync(cancellationToken);
            overdueAmount = await overdueCharges.SumAsync(c => (decimal?)(c.Amount - c.PaidAmount), cancellationToken) ?? 0m;
        }

        return new PatientSummaryDto(
            total,
            active,
            total - active,
            today,
            next7Days,
            noReturnCount,
            noReturnLong,
            newPatients,
            noProfessional,
            overdue,
            overdueAmount);
    }

    public async Task<PatientDetailDto> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var patient = await VisiblePatients().AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, cancellationToken)
            ?? throw new NotFoundException(PatientNotFound);

        return await ToDetailAsync(patient, cancellationToken);
    }

    public async Task<PatientDetailDto> CreateAsync(CreatePatientRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenant = tenantContext.Required;
        if (!AccessRules.CanCreatePatients(tenant))
        {
            throw new ForbiddenAccessException("Seu papel não permite cadastrar pacientes.");
        }

        var professionalIds = request.ProfessionalUserIds.Distinct().ToHashSet();
        if (professionalIds.Count > 0 && !AccessRules.CanManagePatientAssignments(tenant)
            && !professionalIds.SetEquals([tenant.UserId]))
        {
            throw new ForbiddenAccessException("Seu papel não permite vincular pacientes a outros profissionais.");
        }

        // Quem atende e cadastra o paciente passa a ser responsável por ele.
        if (tenant.IsInRole(OrganizationRole.Psychologist))
        {
            professionalIds.Add(tenant.UserId);
        }

        var data = ToPatientData(request);
        await EnsureCpfIsUniqueAsync(data.Cpf, patientId: null, cancellationToken);
        await EnsureProfessionalsAsync(professionalIds, cancellationToken);

        var now = UtcNow;
        var patient = new Patient(tenant.OrganizationId, data, now);
        db.Patients.Add(patient);
        foreach (var professionalId in professionalIds)
        {
            db.PatientProfessionalAssignments.Add(new PatientProfessionalAssignment(tenant.OrganizationId, patient.Id, professionalId, now));
        }

        auditLogger.Record("patient.created", nameof(Patient), patient.Id.ToString(), new { Assignments = professionalIds.Count });
        await db.SaveChangesAsync(cancellationToken);

        return await GetAsync(patient.Id, cancellationToken);
    }

    public async Task<PatientDetailDto> UpdateAsync(Guid id, UpdatePatientRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenant = tenantContext.Required;
        var patient = await VisiblePatients().SingleOrDefaultAsync(p => p.Id == id, cancellationToken)
            ?? throw new NotFoundException(PatientNotFound);

        if (!AccessRules.CanEditPatient(tenant, await IsAssignedToCurrentUserAsync(id, cancellationToken)))
        {
            throw new ForbiddenAccessException("Seu papel não permite editar este paciente.");
        }

        var data = ToPatientData(request);
        await EnsureCpfIsUniqueAsync(data.Cpf, id, cancellationToken);

        patient.Update(data, request.Status!.Value, UtcNow);
        auditLogger.Record("patient.updated", nameof(Patient), id.ToString(), new { Status = patient.Status.ToString() });
        await db.SaveChangesAsync(cancellationToken);

        return await GetAsync(id, cancellationToken);
    }

    public async Task<PatientDetailDto> AssignProfessionalAsync(Guid id, Guid professionalUserId, CancellationToken cancellationToken)
    {
        await EnsureCanManageAssignmentsAsync(id, cancellationToken);
        await EnsureProfessionalsAsync([professionalUserId], cancellationToken);

        var now = UtcNow;
        var assignment = await db.PatientProfessionalAssignments
            .SingleOrDefaultAsync(a => a.PatientId == id && a.ProfessionalUserId == professionalUserId, cancellationToken);

        if (assignment is null)
        {
            db.PatientProfessionalAssignments.Add(new PatientProfessionalAssignment(tenantContext.Required.OrganizationId, id, professionalUserId, now));
        }
        else if (!assignment.IsActive)
        {
            assignment.Reactivate(now);
        }

        auditLogger.Record("patient.assignment.added", nameof(Patient), id.ToString(), new { ProfessionalUserId = professionalUserId });
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    public async Task<PatientDetailDto> UnassignProfessionalAsync(Guid id, Guid professionalUserId, CancellationToken cancellationToken)
    {
        await EnsureCanManageAssignmentsAsync(id, cancellationToken);

        var assignment = await db.PatientProfessionalAssignments
            .SingleOrDefaultAsync(a => a.PatientId == id && a.ProfessionalUserId == professionalUserId && a.IsActive, cancellationToken)
            ?? throw new NotFoundException("Vínculo não encontrado.");

        assignment.End(UtcNow);
        auditLogger.Record("patient.assignment.ended", nameof(Patient), id.ToString(), new { ProfessionalUserId = professionalUserId });
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    /// <summary>Pacientes visíveis ao usuário: todos (papéis administrativos) ou apenas os vinculados.</summary>
    private IQueryable<Patient> VisiblePatients() => db.Patients.VisibleTo(tenantContext.Required);

    /// <summary>Consultas agendadas ou confirmadas que ainda não terminaram.</summary>
    private static IQueryable<Appointment> Upcoming(IQueryable<Appointment> appointments, DateTime nowUtc) =>
        appointments.Where(a => (a.Status == AppointmentStatus.Scheduled || a.Status == AppointmentStatus.Confirmed) && a.EndsAtUtc > nowUtc);

    private IQueryable<Patient> ApplyFilter(IQueryable<Patient> patients, PatientListFilter filter, IQueryable<Appointment> upcoming, ListWindow window)
    {
        var startOfTomorrow = window.StartOfTomorrowUtc;
        var startOfDay7 = window.StartOfDay7Utc;
        var newSince = window.NowUtc.AddDays(-NewPatientDays);
        var today = window.Today;

        return filter switch
        {
            PatientListFilter.Today => patients.Where(p => upcoming.Any(a => a.PatientId == p.Id && a.StartsAtUtc < startOfTomorrow)),
            PatientListFilter.Next7Days => patients.Where(p => upcoming.Any(a => a.PatientId == p.Id && a.StartsAtUtc < startOfDay7)),
            PatientListFilter.NoReturn => patients.Where(p =>
                p.Status == PatientStatus.Active
                && p.Assignments.Any(a => a.IsActive)
                && !upcoming.Any(a => a.PatientId == p.Id)),
            PatientListFilter.Overdue => patients.Where(p => db.Charges.Any(c =>
                c.PatientId == p.Id
                && (c.Status == ChargeStatus.Pending || c.Status == ChargeStatus.PartiallyPaid)
                && c.DueDate < today)),
            PatientListFilter.New => patients.Where(p => p.CreatedAtUtc >= newSince),
            _ => throw new BusinessRuleException("patient.filter-invalid", "Filtro de pacientes desconhecido."),
        };
    }

    /// <summary>Ordenação estável (nome e id desempatam); quem não tem a data vai para o fim.</summary>
    private static IOrderedQueryable<Patient> Sort(
        IQueryable<Patient> patients,
        PatientListSort? sort,
        IQueryable<Appointment> appointments,
        IQueryable<Appointment> upcoming)
    {
        var ordered = sort switch
        {
            PatientListSort.NextAppointment => patients
                .OrderBy(p => !upcoming.Any(a => a.PatientId == p.Id))
                .ThenBy(p => upcoming.Where(a => a.PatientId == p.Id).Min(a => (DateTime?)a.StartsAtUtc)),
            PatientListSort.LastAppointment => patients
                .OrderByDescending(p => appointments
                    .Where(a => a.PatientId == p.Id && a.Status == AppointmentStatus.Completed)
                    .Max(a => (DateTime?)a.StartsAtUtc)),
            _ => patients.OrderBy(p => p.FullName),
        };

        return ordered.ThenBy(p => p.FullName).ThenBy(p => p.Id);
    }

    /// <summary>
    /// Completa a página com a agenda visível (próxima, última, faltas, ritmo) e, para papéis financeiros,
    /// os saldos em aberto. Consultas por lote de ids, nunca uma por paciente.
    /// </summary>
    private async Task<IReadOnlyList<PatientListItemDto>> DescribeAsync(
        IReadOnlyList<PatientRow> rows,
        TenantInfo tenant,
        IQueryable<Appointment> appointments,
        ListWindow window,
        CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }

        var ids = rows.Select(r => r.Id).ToList();
        var nowUtc = window.NowUtc;
        var professionals = await LoadProfessionalsAsync(ids, cancellationToken);

        var completed = await appointments
            .Where(a => ids.Contains(a.PatientId) && a.Status == AppointmentStatus.Completed)
            .Select(a => new { a.PatientId, a.ProfessionalUserId, a.StartsAtUtc })
            .ToListAsync(cancellationToken);

        var upcoming = await Upcoming(appointments, nowUtc)
            .Where(a => ids.Contains(a.PatientId))
            .Select(a => new { a.Id, a.PatientId, a.ProfessionalUserId, a.StartsAtUtc })
            .ToListAsync(cancellationToken);

        var missedSince = nowUtc.AddDays(-MissedLookbackDays);
        var missed = await appointments
            .Where(a => ids.Contains(a.PatientId)
                && (a.Status == AppointmentStatus.NoShow || a.Status == AppointmentStatus.Cancelled)
                && a.StartsAtUtc <= nowUtc
                && a.StartsAtUtc >= missedSince)
            .Select(a => new { a.PatientId, a.StartsAtUtc, a.Status })
            .ToListAsync(cancellationToken);

        Dictionary<Guid, PatientBalanceDto>? balances = null;
        if (AccessRules.CanManageFinance(tenant))
        {
            var today = window.Today;
            var open = await db.Charges
                .Where(c => ids.Contains(c.PatientId) && (c.Status == ChargeStatus.Pending || c.Status == ChargeStatus.PartiallyPaid))
                .Select(c => new { c.PatientId, c.DueDate, Balance = c.Amount - c.PaidAmount })
                .ToListAsync(cancellationToken);
            balances = open
                .GroupBy(c => c.PatientId)
                .ToDictionary(
                    g => g.Key,
                    g => new PatientBalanceDto(g.Where(c => c.DueDate < today).Sum(c => c.Balance), g.Where(c => c.DueDate >= today).Sum(c => c.Balance)));
        }

        var newSince = nowUtc.AddDays(-NewPatientDays);
        return rows.Select(row =>
        {
            var history = completed.Where(c => c.PatientId == row.Id).ToList();
            DateTime? last = history.Count == 0 ? null : history.Max(c => c.StartsAtUtc);

            var nextRow = upcoming.Where(u => u.PatientId == row.Id).MinBy(u => u.StartsAtUtc);
            var next = nextRow is null
                ? null
                : new PatientNextAppointmentDto(
                    nextRow.Id,
                    nextRow.StartsAtUtc,
                    nextRow.ProfessionalUserId,
                    history.Count(c => c.ProfessionalUserId == nextRow.ProfessionalUserId && c.StartsAtUtc < nextRow.StartsAtUtc) + 1);

            var missedRow = missed
                .Where(m => m.PatientId == row.Id && (last is null || m.StartsAtUtc > last))
                .MaxBy(m => m.StartsAtUtc);

            var patientProfessionals = professionals.GetValueOrDefault(row.Id, []);
            var followUp = row.Status == PatientStatus.Inactive ? PatientFollowUp.Inactive
                : next is not null ? PatientFollowUp.Scheduled
                : patientProfessionals.Count == 0 ? PatientFollowUp.NoProfessional
                : PatientFollowUp.NoReturn;

            return new PatientListItemDto(
                row.Id,
                row.FullName,
                row.Phone,
                row.Email,
                row.Status,
                patientProfessionals,
                row.CreatedAtUtc >= newSince,
                followUp,
                next,
                last,
                missedRow is null ? null : new PatientMissedAppointmentDto(missedRow.StartsAtUtc, missedRow.Status),
                PatientRhythmEstimator.Estimate(history.Select(c => c.StartsAtUtc).ToList()),
                balances is null ? null : balances.GetValueOrDefault(row.Id, new PatientBalanceDto(0m, 0m)));
        }).ToList();
    }

    private sealed record PatientRow(Guid Id, string FullName, string Phone, string? Email, PatientStatus Status, DateTime CreatedAtUtc);

    /// <summary>Instantes de referência da lista: agora e os limites de "hoje" e dos próximos 7 dias (São Paulo).</summary>
    private sealed record ListWindow(DateTime NowUtc, DateOnly Today, DateTime StartOfTomorrowUtc, DateTime StartOfDay7Utc)
    {
        public static ListWindow From(TimeProvider timeProvider)
        {
            var today = BusinessCalendar.Today(timeProvider);
            return new ListWindow(
                timeProvider.GetUtcNow().UtcDateTime,
                today,
                BusinessCalendar.StartOfDay(today.AddDays(1)).UtcDateTime,
                BusinessCalendar.StartOfDay(today.AddDays(7)).UtcDateTime);
        }
    }

    private async Task EnsureCanManageAssignmentsAsync(Guid patientId, CancellationToken cancellationToken)
    {
        if (!await VisiblePatients().AnyAsync(p => p.Id == patientId, cancellationToken))
        {
            throw new NotFoundException(PatientNotFound);
        }

        if (!AccessRules.CanManagePatientAssignments(tenantContext.Required))
        {
            throw new ForbiddenAccessException("Seu papel não permite gerenciar vínculos de pacientes.");
        }
    }

    private Task<bool> IsAssignedToCurrentUserAsync(Guid patientId, CancellationToken cancellationToken)
    {
        var userId = tenantContext.Required.UserId;
        return db.PatientProfessionalAssignments
            .AnyAsync(a => a.PatientId == patientId && a.ProfessionalUserId == userId && a.IsActive, cancellationToken);
    }

    /// <summary>Todos devem ser psicólogos com associação ativa na organização ativa.</summary>
    private async Task EnsureProfessionalsAsync(HashSet<Guid> professionalUserIds, CancellationToken cancellationToken)
    {
        if (professionalUserIds.Count == 0)
        {
            return;
        }

        var ids = professionalUserIds.ToList();
        var valid = await db.OrganizationMemberships
            .Where(m => ids.Contains(m.UserId) && m.IsActive && m.Roles.Any(r => r.Role == OrganizationRole.Psychologist))
            .Select(m => m.UserId)
            .ToListAsync(cancellationToken);

        if (valid.Count != ids.Count)
        {
            throw new BusinessRuleException("patient.professional-invalid", "Psicólogo não encontrado nesta organização.");
        }
    }

    private async Task EnsureCpfIsUniqueAsync(string? cpf, Guid? patientId, CancellationToken cancellationToken)
    {
        if (cpf is null)
        {
            return;
        }

        // Verificação em toda a organização (não apenas nos pacientes visíveis ao usuário).
        if (await db.Patients.AnyAsync(p => p.Cpf == cpf && p.Id != patientId, cancellationToken))
        {
            throw new BusinessRuleException("patient.cpf-duplicated", "Já existe um paciente com este CPF nesta organização.");
        }
    }

    private async Task<PatientDetailDto> ToDetailAsync(Patient patient, CancellationToken cancellationToken)
    {
        var tenant = tenantContext.Required;
        var professionals = (await LoadProfessionalsAsync([patient.Id], cancellationToken)).GetValueOrDefault(patient.Id, []);
        var isAssigned = professionals.Any(p => p.UserId == tenant.UserId);

        return new PatientDetailDto(
            patient.Id,
            patient.FullName,
            patient.BirthDate,
            patient.Phone,
            patient.Email,
            patient.Cpf,
            patient.EmergencyContactName,
            patient.EmergencyContactPhone,
            patient.AdministrativeNotes,
            patient.Status,
            patient.CreatedAtUtc,
            patient.UpdatedAtUtc,
            professionals,
            new PatientPermissionsDto(
                AccessRules.CanEditPatient(tenant, isAssigned),
                AccessRules.CanManagePatientAssignments(tenant),
                AccessRules.CanAccessClinical(tenant, isAssigned)));
    }

    private async Task<Dictionary<Guid, IReadOnlyList<ProfessionalDto>>> LoadProfessionalsAsync(List<Guid> patientIds, CancellationToken cancellationToken)
    {
        if (patientIds.Count == 0)
        {
            return [];
        }

        var rows = await (
                from assignment in db.PatientProfessionalAssignments
                join user in db.Users on assignment.ProfessionalUserId equals user.Id
                where patientIds.Contains(assignment.PatientId) && assignment.IsActive
                orderby user.FullName
                select new { assignment.PatientId, user.Id, user.FullName })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(r => r.PatientId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<ProfessionalDto>)g.Select(r => new ProfessionalDto(r.Id, r.FullName)).ToList());
    }

    private static PatientData ToPatientData(SavePatientRequest request)
    {
        // Os atributos de validação já garantiram o formato; aqui apenas normalizamos.
        BrazilianFormats.TryNormalizePhone(request.Phone, out var phone);
        string? cpf = BrazilianFormats.TryNormalizeCpf(request.Cpf, out var cpfDigits) ? cpfDigits : null;
        string? emergencyPhone = BrazilianFormats.TryNormalizePhone(request.EmergencyContactPhone, out var emergencyDigits) ? emergencyDigits : null;

        return new PatientData(
            request.FullName,
            request.BirthDate,
            phone,
            request.Email,
            cpf,
            request.EmergencyContactName,
            emergencyPhone,
            request.AdministrativeNotes);
    }
}
