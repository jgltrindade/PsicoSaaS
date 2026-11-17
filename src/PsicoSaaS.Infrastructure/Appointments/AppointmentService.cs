using System.Data;
using Microsoft.EntityFrameworkCore;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Authorization;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Domain.Exceptions;
using PsicoSaaS.Infrastructure.Patients;
using PsicoSaaS.Infrastructure.Persistence;

namespace PsicoSaaS.Infrastructure.Appointments;

/// <summary>
/// Agenda da organização ativa. Regras: paciente ativo e vinculado ao psicólogo da consulta;
/// psicólogo sem papel administrativo vê e altera só as próprias consultas; sem sobreposição de
/// consultas que ocupam o horário (agendada, confirmada, concluída) do mesmo profissional, salvo se
/// <see cref="ISchedulingPolicy.AllowOverlappingAppointments"/> estiver habilitado no servidor.
/// </summary>
public sealed class AppointmentService(
    AppDbContext db,
    ITenantContext tenantContext,
    IAuditLogger auditLogger,
    ISchedulingPolicy schedulingPolicy,
    TimeProvider timeProvider) : IAppointmentService
{
    private const string AppointmentNotFound = "Consulta não encontrada.";

    private DateTime UtcNow => timeProvider.GetUtcNow().UtcDateTime;

    public async Task<IReadOnlyList<AppointmentDto>> ListAsync(AppointmentRangeQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var from = query.From!.Value.UtcDateTime;
        var to = query.To!.Value.UtcDateTime;
        if (to <= from || (to - from).TotalDays > AppointmentRangeQuery.MaxRangeDays)
        {
            throw new BusinessRuleException("appointment.range", $"Informe um período válido de até {AppointmentRangeQuery.MaxRangeDays} dias.");
        }

        var appointments = VisibleAppointments().Where(a => a.StartsAtUtc < to && a.EndsAtUtc > from);
        if (query.ProfessionalUserId is { } professionalUserId)
        {
            appointments = appointments.Where(a => a.ProfessionalUserId == professionalUserId);
        }

        if (query.PatientId is { } patientId)
        {
            appointments = appointments.Where(a => a.PatientId == patientId);
        }

        return await ProjectAsync(appointments.OrderBy(a => a.StartsAtUtc), cancellationToken);
    }

    public async Task<PagedResult<AppointmentDto>> ListForPatientAsync(Guid patientId, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        await EnsurePatientVisibleAsync(patientId, cancellationToken);
        var (currentPage, size) = Paging.Normalize(page, pageSize);

        var appointments = VisibleAppointments().Where(a => a.PatientId == patientId);
        var total = await appointments.CountAsync(cancellationToken);
        var items = await ProjectAsync(
            appointments.OrderByDescending(a => a.StartsAtUtc).Skip((currentPage - 1) * size).Take(size),
            cancellationToken);

        return new PagedResult<AppointmentDto>(items, currentPage, size, total);
    }

    public async Task<AppointmentDto> GetAsync(Guid id, CancellationToken cancellationToken) =>
        (await ProjectAsync(VisibleAppointments().Where(a => a.Id == id), cancellationToken)).SingleOrDefault()
        ?? throw new NotFoundException(AppointmentNotFound);

    public async Task<AppointmentDto> CreateAsync(CreateAppointmentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenant = tenantContext.Required;
        var schedule = ToSchedule(request);
        var patientId = request.PatientId!.Value;

        if (!AccessRules.CanManageAppointment(tenant, schedule.ProfessionalUserId))
        {
            throw new ForbiddenAccessException("Seu papel permite agendar apenas as próprias consultas.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await LockProfessionalScheduleAsync(schedule.ProfessionalUserId, cancellationToken);

        await EnsurePatientCanBeScheduledAsync(patientId, schedule.ProfessionalUserId, cancellationToken);
        await EnsureUnitAsync(schedule.UnitId, currentUnitId: null, cancellationToken);
        await EnsureNoOverlapAsync(schedule, appointmentId: null, cancellationToken);

        var appointment = new Appointment(tenant.OrganizationId, patientId, tenant.UserId, schedule, UtcNow);
        db.Appointments.Add(appointment);
        auditLogger.Record("appointment.created", nameof(Appointment), appointment.Id.ToString());

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await GetAsync(appointment.Id, cancellationToken);
    }

    public async Task<AppointmentDto> UpdateAsync(Guid id, UpdateAppointmentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenant = tenantContext.Required;
        var schedule = ToSchedule(request);

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var appointment = await LoadForChangeAsync(id, cancellationToken);

        if (!AccessRules.CanManageAppointment(tenant, schedule.ProfessionalUserId))
        {
            throw new ForbiddenAccessException("Seu papel permite agendar apenas as próprias consultas.");
        }

        // Bloqueia a agenda dos profissionais envolvidos (origem e destino) em ordem estável.
        foreach (var professionalUserId in new[] { appointment.ProfessionalUserId, schedule.ProfessionalUserId }.Distinct().Order())
        {
            await LockProfessionalScheduleAsync(professionalUserId, cancellationToken);
        }

        if (schedule.ProfessionalUserId != appointment.ProfessionalUserId)
        {
            await EnsurePatientCanBeScheduledAsync(appointment.PatientId, schedule.ProfessionalUserId, cancellationToken);
        }

        await EnsureUnitAsync(schedule.UnitId, appointment.UnitId, cancellationToken);
        await EnsureNoOverlapAsync(schedule, appointment.Id, cancellationToken);

        var charge = await LoadActiveChargeAsync(appointment.Id, cancellationToken);
        if (charge is not null && charge.HasActivePayments && decimal.Round(schedule.Price, 2) != appointment.Price)
        {
            throw new BusinessRuleException(
                "appointment.price-locked",
                "Esta consulta já tem pagamento registrado: o valor não pode ser alterado aqui. Peça ao financeiro para estornar a cobrança e gerar uma nova.");
        }

        var oldPrice = appointment.Price;
        var oldDate = BusinessCalendar.ToLocalDate(appointment.StartsAtUtc);
        var now = UtcNow;
        appointment.Reschedule(schedule, now);
        auditLogger.Record("appointment.updated", nameof(Appointment), appointment.Id.ToString());

        if (charge is not null)
        {
            var adjustment = charge.FollowAppointmentChange(oldPrice, appointment.Price, oldDate, BusinessCalendar.ToLocalDate(appointment.StartsAtUtc), now);
            if (adjustment.HasChanges)
            {
                auditLogger.Record("charge.followed-appointment", nameof(Charge), charge.Id.ToString(), adjustment);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await GetAsync(appointment.Id, cancellationToken);
    }

    public Task<AppointmentDto> ConfirmAsync(Guid id, CancellationToken cancellationToken) =>
        ChangeStatusAsync(id, "appointment.confirmed", a => a.Confirm(UtcNow), cancellationToken);

    /// <summary>
    /// Cancela a consulta e, na mesma gravação, a cobrança pendente sem pagamentos (histórico preservado:
    /// a cobrança fica "Cancelada" com o motivo). Com pagamento registrado, o cancelamento é recusado até o
    /// financeiro estornar: dinheiro recebido nunca é mexido automaticamente.
    /// </summary>
    public async Task<AppointmentDto> CancelAsync(Guid id, string reason, CancellationToken cancellationToken)
    {
        var appointment = await LoadForChangeAsync(id, cancellationToken);
        var charge = await LoadActiveChargeAsync(appointment.Id, cancellationToken);
        if (charge is not null && charge.HasActivePayments)
        {
            throw new BusinessRuleException(
                "appointment.charge-paid",
                "Esta consulta tem pagamento registrado. Peça ao financeiro para estornar a cobrança antes de cancelar. Se a política for cobrar o cancelamento tardio, registre como falta.");
        }

        var now = UtcNow;
        appointment.Cancel(reason, now);
        auditLogger.Record("appointment.cancelled", nameof(Appointment), appointment.Id.ToString(), new { Status = appointment.Status.ToString() });

        if (charge is not null)
        {
            charge.Cancel(Charge.CancelledWithAppointmentReason, now);
            auditLogger.Record("charge.cancelled-with-appointment", nameof(Charge), charge.Id.ToString());
        }

        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(appointment.Id, cancellationToken);
    }

    public Task<AppointmentDto> CompleteAsync(Guid id, CancellationToken cancellationToken) =>
        ChangeStatusAsync(id, "appointment.completed", a => a.Complete(UtcNow), cancellationToken);

    public Task<AppointmentDto> MarkNoShowAsync(Guid id, CancellationToken cancellationToken) =>
        ChangeStatusAsync(id, "appointment.no-show", a => a.MarkNoShow(UtcNow), cancellationToken);

    private async Task<AppointmentDto> ChangeStatusAsync(Guid id, string auditAction, Action<Appointment> change, CancellationToken cancellationToken)
    {
        var appointment = await LoadForChangeAsync(id, cancellationToken);
        change(appointment);

        // O motivo do cancelamento não vai para a auditoria (texto livre pode conter dados pessoais).
        auditLogger.Record(auditAction, nameof(Appointment), appointment.Id.ToString(), new { Status = appointment.Status.ToString() });
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(appointment.Id, cancellationToken);
    }

    /// <summary>Cobrança que ainda conta para a consulta (não cancelada nem estornada).</summary>
    private Task<Charge?> LoadActiveChargeAsync(Guid appointmentId, CancellationToken cancellationToken) =>
        db.Charges.SingleOrDefaultAsync(
            c => c.AppointmentId == appointmentId && c.Status != ChargeStatus.Cancelled && c.Status != ChargeStatus.Refunded,
            cancellationToken);

    /// <summary>Consulta visível e que o usuário pode alterar (404 se invisível, 403 se só leitura).</summary>
    private async Task<Appointment> LoadForChangeAsync(Guid id, CancellationToken cancellationToken)
    {
        var appointment = await VisibleAppointments().SingleOrDefaultAsync(a => a.Id == id, cancellationToken)
            ?? throw new NotFoundException(AppointmentNotFound);

        if (!AccessRules.CanManageAppointment(tenantContext.Required, appointment.ProfessionalUserId))
        {
            throw new ForbiddenAccessException("Seu papel não permite alterar esta consulta.");
        }

        return appointment;
    }

    private IQueryable<Appointment> VisibleAppointments()
    {
        var tenant = tenantContext.Required;
        if (AccessRules.CanViewAllAppointments(tenant))
        {
            return db.Appointments;
        }

        if (tenant.IsInRole(OrganizationRole.Psychologist))
        {
            var userId = tenant.UserId;
            return db.Appointments.Where(a => a.ProfessionalUserId == userId);
        }

        return db.Appointments.Where(_ => false);
    }

    /// <summary>
    /// Serializa agendamentos concorrentes do mesmo profissional: bloqueia a linha da associação
    /// (SELECT ... FOR UPDATE) até o fim da transação. O MySQL não tem exclusion constraint; sem
    /// esse bloqueio, duas requisições simultâneas poderiam passar pela checagem de sobreposição.
    /// </summary>
    private async Task LockProfessionalScheduleAsync(Guid professionalUserId, CancellationToken cancellationToken)
    {
        var organizationId = tenantContext.Required.OrganizationId;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT Id FROM OrganizationMemberships WHERE OrganizationId = {organizationId} AND UserId = {professionalUserId} FOR UPDATE",
            cancellationToken);
    }

    private async Task EnsurePatientVisibleAsync(Guid patientId, CancellationToken cancellationToken)
    {
        if (!await db.Patients.VisibleTo(tenantContext.Required).AnyAsync(p => p.Id == patientId, cancellationToken))
        {
            throw new NotFoundException("Paciente não encontrado.");
        }
    }

    private async Task EnsurePatientCanBeScheduledAsync(Guid patientId, Guid professionalUserId, CancellationToken cancellationToken)
    {
        var patient = await db.Patients.VisibleTo(tenantContext.Required)
            .Where(p => p.Id == patientId)
            .Select(p => new
            {
                p.Status,
                IsAssigned = p.Assignments.Any(a => a.IsActive && a.ProfessionalUserId == professionalUserId),
            })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new BusinessRuleException("appointment.patient-invalid", "Paciente não encontrado nesta organização.");

        if (patient.Status != PatientStatus.Active)
        {
            throw new BusinessRuleException("appointment.patient-inactive", "Pacientes inativos não podem ser agendados.");
        }

        var isActivePsychologist = await db.OrganizationMemberships.AnyAsync(
            m => m.UserId == professionalUserId && m.IsActive && m.Roles.Any(r => r.Role == OrganizationRole.Psychologist),
            cancellationToken);
        if (!isActivePsychologist)
        {
            throw new BusinessRuleException("appointment.professional-invalid", "Psicólogo não encontrado nesta organização.");
        }

        if (!patient.IsAssigned)
        {
            throw new BusinessRuleException(
                "appointment.professional-not-assigned",
                "O psicólogo precisa estar vinculado ao paciente para agendar a consulta.");
        }
    }

    /// <summary>Unidade nova precisa existir e estar ativa; manter a unidade atual (mesmo inativa) é permitido.</summary>
    private async Task EnsureUnitAsync(Guid? unitId, Guid? currentUnitId, CancellationToken cancellationToken)
    {
        if (unitId is null || unitId == currentUnitId)
        {
            return;
        }

        if (!await db.OrganizationUnits.AnyAsync(u => u.Id == unitId && u.IsActive, cancellationToken))
        {
            throw new BusinessRuleException("appointment.unit-invalid", "Unidade não encontrada ou inativa.");
        }
    }

    private async Task EnsureNoOverlapAsync(AppointmentSchedule schedule, Guid? appointmentId, CancellationToken cancellationToken)
    {
        if (schedulingPolicy.AllowOverlappingAppointments)
        {
            // Exceção explícita da especificação (§4.3); as demais regras e o bloqueio da agenda continuam valendo.
            return;
        }

        var start = schedule.StartsAtUtc;
        var end = start.AddMinutes(schedule.DurationMinutes);
        var blocking = Appointment.BlockingStatuses.ToList();

        // Consulta sem filtro de visibilidade: a checagem considera toda a agenda do profissional.
        var conflict = await db.Appointments.AnyAsync(
            a => a.ProfessionalUserId == schedule.ProfessionalUserId
                && a.Id != appointmentId
                && blocking.Contains(a.Status)
                && a.StartsAtUtc < end
                && a.EndsAtUtc > start,
            cancellationToken);

        if (conflict)
        {
            throw new BusinessRuleException("appointment.overlap", "O psicólogo já possui uma consulta nesse horário.");
        }
    }

    private async Task<List<AppointmentDto>> ProjectAsync(IQueryable<Appointment> appointments, CancellationToken cancellationToken)
    {
        var rows = await (
                from appointment in appointments
                join patient in db.Patients on appointment.PatientId equals patient.Id
                join professional in db.Users on appointment.ProfessionalUserId equals professional.Id
                join unit in db.OrganizationUnits on appointment.UnitId equals (Guid?)unit.Id into units
                from unit in units.DefaultIfEmpty()
                select new
                {
                    Appointment = appointment,
                    PatientName = patient.FullName,
                    ProfessionalName = professional.FullName,
                    UnitName = unit != null ? unit.Name : null,
                })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var tenant = tenantContext.Required;
        return rows.Select(r =>
        {
            var a = r.Appointment;
            var canManage = AccessRules.CanManageAppointment(tenant, a.ProfessionalUserId);
            return new AppointmentDto(
                a.Id,
                a.PatientId,
                r.PatientName,
                a.ProfessionalUserId,
                r.ProfessionalName,
                a.StartsAtUtc,
                a.EndsAtUtc,
                a.DurationMinutes,
                a.Modality,
                a.Status,
                a.Price,
                a.AdministrativeNotes,
                a.CancellationReason,
                a.UnitId,
                r.UnitName,
                new AppointmentPermissionsDto(
                    canManage && a.IsOpen,
                    canManage && a.IsOpen,
                    tenant.IsInRole(OrganizationRole.Psychologist) && a.ProfessionalUserId == tenant.UserId));
        }).ToList();
    }

    private static AppointmentSchedule ToSchedule(ScheduleAppointmentRequest request) => new(
        request.ProfessionalUserId!.Value,
        request.StartsAt!.Value.UtcDateTime,
        request.DurationMinutes,
        request.Modality!.Value,
        request.Price,
        request.AdministrativeNotes,
        request.UnitId);
}
