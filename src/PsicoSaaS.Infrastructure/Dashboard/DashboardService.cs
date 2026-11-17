using Microsoft.EntityFrameworkCore;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Authorization;
using PsicoSaaS.Application.Dashboard;
using PsicoSaaS.Application.Finance;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Infrastructure.Common;
using PsicoSaaS.Infrastructure.Patients;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Infrastructure.Dashboard;

/// <summary>
/// Agrega dados já protegidos pelos serviços de cada módulo: a agenda reaproveita as regras de
/// visibilidade de <see cref="IAppointmentService"/> e o financeiro só é consultado para papéis financeiros.
/// Nenhum conteúdo clínico é exposto, apenas a contagem de rascunhos do próprio psicólogo.
/// </summary>
public sealed class DashboardService(
    AppDbContext db,
    ITenantContext tenantContext,
    IAppointmentService appointmentService,
    IFinanceService financeService,
    TimeProvider timeProvider) : IDashboardService
{
    private const int UpcomingDays = 7;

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

        int? activePatients = AccessRules.CanViewAllPatients(tenant) || tenant.IsInRole(OrganizationRole.Psychologist)
            ? await db.Patients.VisibleTo(tenant).CountAsync(p => p.Status == PatientStatus.Active, cancellationToken)
            : null;

        int? drafts = tenant.IsInRole(OrganizationRole.Psychologist)
            ? await db.ClinicalRecords.CountAsync(
                r => r.AuthorUserId == tenant.UserId && r.Status == ClinicalRecordStatus.Draft, cancellationToken)
            : null;

        var finance = AccessRules.CanManageFinance(tenant)
            ? await financeService.GetSummaryAsync(startDate: null, endDate: null, cancellationToken)
            : null;

        return new DashboardSummaryDto(
            today,
            todayAppointments,
            upcoming.Count(a => a.Status is AppointmentStatus.Scheduled or AppointmentStatus.Confirmed),
            activePatients,
            drafts,
            finance);
    }
}
