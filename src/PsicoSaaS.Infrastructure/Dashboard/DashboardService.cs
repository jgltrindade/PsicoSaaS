using Microsoft.EntityFrameworkCore;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Authorization;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Application.Dashboard;
using PsicoSaaS.Application.Finance;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Domain.Exceptions;
using PsicoSaaS.Infrastructure.Patients;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Infrastructure.Dashboard;

/// <summary>
/// Agrega dados já protegidos pelos serviços de cada módulo: a agenda reaproveita as regras de
/// visibilidade de <see cref="IAppointmentService"/> e o financeiro só é consultado para papéis financeiros.
/// Nenhum conteúdo clínico é exposto: só contagens, datas e a situação (rascunho/finalizado) dos
/// registros, e apenas para o psicólogo que tem acesso clínico à consulta.
/// </summary>
public sealed class DashboardService(
    AppDbContext db,
    ITenantContext tenantContext,
    IAppointmentService appointmentService,
    IFinanceService financeService,
    TimeProvider timeProvider) : IDashboardService
{
    private const int UpcomingDays = 7;
    private const int WeekDays = 7;
    private const int InactiveAfterDays = 30;
    private const int MaxAttentionItems = 6;
    private const int MaxDaysFromToday = 366;

    private static readonly AppointmentStatus[] UpcomingStatuses = [AppointmentStatus.Scheduled, AppointmentStatus.Confirmed];

    public async Task<DashboardSummaryDto> GetSummaryAsync(CancellationToken cancellationToken)
    {
        var tenant = tenantContext.Required;
        var today = BusinessCalendar.Today(timeProvider);
        var tomorrow = BusinessCalendar.StartOfDay(today.AddDays(1));

        var todayAppointments = await appointmentService.ListAsync(
            new AppointmentRangeQuery { From = BusinessCalendar.StartOfDay(today), To = tomorrow },
            cancellationToken);

        var upcoming = await appointmentService.ListAsync(
            new AppointmentRangeQuery { From = tomorrow, To = BusinessCalendar.StartOfDay(today.AddDays(1 + UpcomingDays)) },
            cancellationToken);

        var seesPatients = AccessRules.CanViewAllPatients(tenant) || tenant.IsInRole(OrganizationRole.Psychologist);
        int? activePatients = null;
        int? withoutReturn = null;
        if (seesPatients)
        {
            var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
            var active = db.Patients.VisibleTo(tenant).Where(p => p.Status == PatientStatus.Active);
            activePatients = await active.CountAsync(cancellationToken);
            withoutReturn = await active.CountAsync(
                p => !db.Appointments.Any(a => a.PatientId == p.Id && a.StartsAtUtc > nowUtc && UpcomingStatuses.Contains(a.Status)),
                cancellationToken);
        }

        int? drafts = tenant.IsInRole(OrganizationRole.Psychologist)
            ? await db.ClinicalRecords.CountAsync(
                r => r.AuthorUserId == tenant.UserId && r.Status == ClinicalRecordStatus.Draft, cancellationToken)
            : null;

        var finance = AccessRules.CanManageFinance(tenant)
            ? await financeService.GetSummaryAsync(startDate: null, endDate: null, cancellationToken)
            : null;

        var attention = seesPatients ? await AttentionAsync(tenant, cancellationToken) : null;

        return new DashboardSummaryDto(
            today,
            todayAppointments,
            upcoming.Count(a => a.Status is AppointmentStatus.Scheduled or AppointmentStatus.Confirmed),
            activePatients,
            drafts,
            finance,
            withoutReturn,
            attention);
    }

    public async Task<DashboardDayDto> GetDayAsync(DateOnly? day, DateOnly? weekStart, CancellationToken cancellationToken)
    {
        var today = BusinessCalendar.Today(timeProvider);
        var selected = day ?? today;
        var start = weekStart ?? selected;
        if (Math.Abs(selected.DayNumber - today.DayNumber) > MaxDaysFromToday || Math.Abs(start.DayNumber - today.DayNumber) > MaxDaysFromToday)
        {
            throw new BusinessRuleException("dashboard.date-range", "Escolha uma data até um ano antes ou depois de hoje.");
        }

        var weekAppointments = await appointmentService.ListAsync(
            new AppointmentRangeQuery { From = BusinessCalendar.StartOfDay(start), To = BusinessCalendar.StartOfDay(start.AddDays(WeekDays)) },
            cancellationToken);
        var week = Enumerable.Range(0, WeekDays)
            .Select(offset => start.AddDays(offset))
            .Select(d => new DashboardDayCountDto(
                d,
                weekAppointments.Count(a => a.Status != AppointmentStatus.Cancelled && BusinessCalendar.ToLocalDate(a.StartsAtUtc) == d)))
            .ToList();

        var dayAppointments = await appointmentService.ListAsync(
            new AppointmentRangeQuery { From = BusinessCalendar.StartOfDay(selected), To = BusinessCalendar.StartOfDay(selected.AddDays(1)) },
            cancellationToken);
        // A consulta que começou no dia anterior e invade este não entra na lista do dia.
        dayAppointments = dayAppointments.Where(a => BusinessCalendar.ToLocalDate(a.StartsAtUtc) == selected).ToList();

        var appointments = await DescribeAsync(dayAppointments, cancellationToken);
        var next = await NextAsync(dayAppointments, cancellationToken);
        return new DashboardDayDto(selected, start, week, appointments, next);
    }

    private async Task<IReadOnlyList<DashboardAppointmentDto>> DescribeAsync(
        IReadOnlyList<AppointmentDto> appointments,
        CancellationToken cancellationToken)
    {
        if (appointments.Count == 0)
        {
            return [];
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var patientIds = appointments.Select(a => a.PatientId).Distinct().ToList();

        // Situação do registro só para as consultas em que o usuário tem acesso clínico.
        var clinicalIds = appointments.Where(a => a.Permissions.CanAccessClinical).Select(a => a.Id).ToList();
        var recordStatuses = clinicalIds.Count == 0
            ? new Dictionary<Guid, ClinicalRecordStatus>()
            : await db.ClinicalRecords
                .Where(r => r.AppointmentId != null && clinicalIds.Contains(r.AppointmentId.Value))
                .Select(r => new { AppointmentId = r.AppointmentId!.Value, r.Status })
                .ToDictionaryAsync(r => r.AppointmentId, r => r.Status, cancellationToken);

        var completed = await db.Appointments
            .Where(a => patientIds.Contains(a.PatientId) && a.Status == AppointmentStatus.Completed)
            .Select(a => new { a.PatientId, a.ProfessionalUserId, a.StartsAtUtc })
            .ToListAsync(cancellationToken);

        var withUpcoming = await db.Appointments
            .Where(a => patientIds.Contains(a.PatientId) && a.StartsAtUtc > nowUtc && UpcomingStatuses.Contains(a.Status))
            .Select(a => a.PatientId)
            .Distinct()
            .ToListAsync(cancellationToken);

        return appointments
            .Select(a => new DashboardAppointmentDto(
                a,
                recordStatuses.TryGetValue(a.Id, out var status) ? status : null,
                !completed.Any(c => c.PatientId == a.PatientId && c.ProfessionalUserId == a.ProfessionalUserId && c.StartsAtUtc < a.StartsAtUtc),
                withUpcoming.Contains(a.PatientId)))
            .ToList();
    }

    /// <summary>Primeira consulta do dia ainda por acontecer (agendada ou confirmada).</summary>
    private async Task<DashboardNextAppointmentDto?> NextAsync(
        IReadOnlyList<AppointmentDto> appointments,
        CancellationToken cancellationToken)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var next = appointments
            .Where(a => a.Status is AppointmentStatus.Scheduled or AppointmentStatus.Confirmed && a.EndsAtUtc > nowUtc)
            .MinBy(a => a.StartsAtUtc);
        if (next is null)
        {
            return null;
        }

        var patient = await db.Patients
            .Where(p => p.Id == next.PatientId)
            .Select(p => new { p.BirthDate, p.Phone, p.CreatedAtUtc })
            .SingleAsync(cancellationToken);

        var previousSessions = await db.Appointments.CountAsync(
            a => a.PatientId == next.PatientId
                && a.ProfessionalUserId == next.ProfessionalUserId
                && a.Status == AppointmentStatus.Completed
                && a.StartsAtUtc < next.StartsAtUtc,
            cancellationToken);

        DashboardClinicalSummaryDto? clinical = null;
        if (next.Permissions.CanAccessClinical)
        {
            var records = db.ClinicalRecords.Where(r => r.PatientId == next.PatientId);
            var last = await records
                .OrderByDescending(r => r.CreatedAtUtc)
                .Select(r => new { r.CreatedAtUtc, r.Status })
                .FirstOrDefaultAsync(cancellationToken);
            clinical = new DashboardClinicalSummaryDto(
                last?.CreatedAtUtc,
                last?.Status,
                await records.CountAsync(cancellationToken),
                await db.AudioRecordings.CountAsync(a => a.PatientId == next.PatientId && a.DeletedAtUtc == null, cancellationToken));
        }

        return new DashboardNextAppointmentDto(
            next.Id,
            patient.BirthDate,
            patient.Phone,
            patient.CreatedAtUtc,
            previousSessions + 1,
            clinical);
    }

    /// <summary>
    /// Até <see cref="MaxAttentionItems"/> pacientes, um item por paciente, na ordem: rascunhos do próprio
    /// psicólogo, faltas recentes sem remarcação e pacientes há 30 dias ou mais sem consulta.
    /// </summary>
    private async Task<IReadOnlyList<DashboardAttentionItemDto>> AttentionAsync(TenantInfo tenant, CancellationToken cancellationToken)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var cutoffUtc = nowUtc.AddDays(-InactiveAfterDays);
        var visible = db.Patients.VisibleTo(tenant);
        var items = new List<DashboardAttentionItemDto>();

        if (tenant.IsInRole(OrganizationRole.Psychologist))
        {
            var userId = tenant.UserId;
            var drafts = await db.ClinicalRecords
                .Where(r => r.AuthorUserId == userId && r.Status == ClinicalRecordStatus.Draft)
                .Join(visible, r => r.PatientId, p => p.Id, (r, p) => new { r.PatientId, p.FullName, r.AppointmentId, r.CreatedAtUtc })
                .OrderBy(r => r.CreatedAtUtc)
                .Take(MaxAttentionItems)
                .ToListAsync(cancellationToken);
            var appointmentIds = drafts.Where(d => d.AppointmentId != null).Select(d => d.AppointmentId!.Value).ToList();
            var startsAt = await db.Appointments
                .Where(a => appointmentIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, a => a.StartsAtUtc, cancellationToken);
            items.AddRange(drafts.Select(d => new DashboardAttentionItemDto(
                d.PatientId,
                d.FullName,
                DashboardAttentionReasons.Draft,
                d.AppointmentId is { } id && startsAt.TryGetValue(id, out var at) ? at : d.CreatedAtUtc,
                d.AppointmentId)));
        }

        var noShows = await appointmentService.ListAsync(
            new AppointmentRangeQuery { From = new DateTimeOffset(cutoffUtc, TimeSpan.Zero), To = new DateTimeOffset(nowUtc, TimeSpan.Zero) },
            cancellationToken);
        var noShowPatients = noShows.Where(a => a.Status == AppointmentStatus.NoShow).Select(a => a.PatientId).Distinct().ToList();
        var rescheduled = noShowPatients.Count == 0
            ? []
            : await db.Appointments
                .Where(a => noShowPatients.Contains(a.PatientId) && a.StartsAtUtc > nowUtc && UpcomingStatuses.Contains(a.Status))
                .Select(a => a.PatientId)
                .Distinct()
                .ToListAsync(cancellationToken);
        items.AddRange(noShows
            .Where(a => a.Status == AppointmentStatus.NoShow && !rescheduled.Contains(a.PatientId))
            .OrderByDescending(a => a.StartsAtUtc)
            .Select(a => new DashboardAttentionItemDto(a.PatientId, a.PatientName, DashboardAttentionReasons.NoShow, a.StartsAtUtc, a.Id)));

        var inactive = await visible
            .Where(p => p.Status == PatientStatus.Active
                && db.Appointments.Any(a => a.PatientId == p.Id && a.Status == AppointmentStatus.Completed)
                && !db.Appointments.Any(a => a.PatientId == p.Id && a.Status != AppointmentStatus.Cancelled && a.StartsAtUtc >= cutoffUtc))
            .Select(p => new
            {
                p.Id,
                p.FullName,
                LastUtc = db.Appointments
                    .Where(a => a.PatientId == p.Id && a.Status == AppointmentStatus.Completed)
                    .Max(a => (DateTime?)a.StartsAtUtc),
            })
            .OrderBy(p => p.LastUtc)
            .Take(MaxAttentionItems)
            .ToListAsync(cancellationToken);
        items.AddRange(inactive.Select(p => new DashboardAttentionItemDto(p.Id, p.FullName, DashboardAttentionReasons.Inactive, p.LastUtc, null)));

        return items
            .DistinctBy(i => i.PatientId)
            .Take(MaxAttentionItems)
            .ToList();
    }
}
