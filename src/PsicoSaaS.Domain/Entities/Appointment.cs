using PsicoSaaS.Domain.Common;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Domain.Exceptions;

namespace PsicoSaaS.Domain.Entities;

/// <summary>
/// Consulta. Horários em UTC; o preço é um retrato do valor no momento do agendamento.
/// Consultas não são excluídas: cancelamento e falta preservam o histórico.
/// </summary>
public class Appointment : ITenantOwned
{
    public const int MinDurationMinutes = 15;
    public const int MaxDurationMinutes = 240;
    public const decimal MaxPrice = 100_000m;
    public const int AdministrativeNotesMaxLength = 1000;
    public const int CancellationReasonMaxLength = 500;

    private Appointment()
    {
    }

    public Appointment(
        Guid organizationId,
        Guid patientId,
        Guid createdByUserId,
        AppointmentSchedule schedule,
        DateTime nowUtc)
    {
        Id = Guid.CreateVersion7();
        OrganizationId = organizationId;
        PatientId = patientId;
        CreatedByUserId = createdByUserId;
        Status = AppointmentStatus.Scheduled;
        CreatedAtUtc = nowUtc;
        Apply(schedule, nowUtc);
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid PatientId { get; private set; }

    public Guid ProfessionalUserId { get; private set; }

    /// <summary>Unidade de atendimento (opcional; clínicas com mais de um endereço).</summary>
    public Guid? UnitId { get; private set; }

    public DateTime StartsAtUtc { get; private set; }

    /// <summary>Persistido para consultas de sobreposição e de intervalo.</summary>
    public DateTime EndsAtUtc { get; private set; }

    public int DurationMinutes { get; private set; }

    public AppointmentModality Modality { get; private set; }

    public AppointmentStatus Status { get; private set; }

    public decimal Price { get; private set; }

    public string? AdministrativeNotes { get; private set; }

    public string? CancellationReason { get; private set; }

    public Guid CreatedByUserId { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public DateTime UpdatedAtUtc { get; private set; }

    public DateTime? ConfirmedAtUtc { get; private set; }

    public DateTime? CancelledAtUtc { get; private set; }

    public DateTime? CompletedAtUtc { get; private set; }

    /// <summary>Agendada ou confirmada: pode ser editada, confirmada, cancelada, concluída ou marcada como falta.</summary>
    public bool IsOpen => IsOpenStatus(Status);

    /// <summary>Status que ocupam o horário do profissional (impedem sobreposição).</summary>
    public static IReadOnlyList<AppointmentStatus> BlockingStatuses { get; } =
        [AppointmentStatus.Scheduled, AppointmentStatus.Confirmed, AppointmentStatus.Completed];

    public static bool IsOpenStatus(AppointmentStatus status) =>
        status is AppointmentStatus.Scheduled or AppointmentStatus.Confirmed;

    public void Reschedule(AppointmentSchedule schedule, DateTime nowUtc)
    {
        EnsureOpen("editada");
        Apply(schedule, nowUtc);
    }

    public void Confirm(DateTime nowUtc)
    {
        if (Status != AppointmentStatus.Scheduled)
        {
            throw new BusinessRuleException("appointment.invalid-status", "Somente consultas agendadas podem ser confirmadas.");
        }

        Status = AppointmentStatus.Confirmed;
        ConfirmedAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
    }

    public void Cancel(string reason, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        EnsureOpen("cancelada");
        Status = AppointmentStatus.Cancelled;
        CancellationReason = reason.Trim();
        CancelledAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
    }

    public void Complete(DateTime nowUtc)
    {
        EnsureOpen("concluída");
        EnsureStarted(nowUtc, "concluída");
        Status = AppointmentStatus.Completed;
        CompletedAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
    }

    public void MarkNoShow(DateTime nowUtc)
    {
        EnsureOpen("marcada como falta");
        EnsureStarted(nowUtc, "marcada como falta");
        Status = AppointmentStatus.NoShow;
        UpdatedAtUtc = nowUtc;
    }

    private void Apply(AppointmentSchedule schedule, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        if (schedule.ProfessionalUserId == Guid.Empty)
        {
            throw new ArgumentException("Profissional é obrigatório.", nameof(schedule));
        }

        if (schedule.DurationMinutes is < MinDurationMinutes or > MaxDurationMinutes)
        {
            throw new BusinessRuleException("appointment.duration", $"A duração deve ficar entre {MinDurationMinutes} e {MaxDurationMinutes} minutos.");
        }

        if (schedule.Price is < 0 or > MaxPrice)
        {
            throw new BusinessRuleException("appointment.price", "Informe um valor válido para a consulta.");
        }

        ProfessionalUserId = schedule.ProfessionalUserId;
        StartsAtUtc = DateTime.SpecifyKind(schedule.StartsAtUtc, DateTimeKind.Utc);
        DurationMinutes = schedule.DurationMinutes;
        EndsAtUtc = StartsAtUtc.AddMinutes(DurationMinutes);
        Modality = schedule.Modality;
        Price = decimal.Round(schedule.Price, 2);
        AdministrativeNotes = string.IsNullOrWhiteSpace(schedule.AdministrativeNotes) ? null : schedule.AdministrativeNotes.Trim();
        UnitId = schedule.UnitId;
        UpdatedAtUtc = nowUtc;
    }

    private void EnsureOpen(string action)
    {
        if (!IsOpen)
        {
            throw new BusinessRuleException("appointment.invalid-status", $"Esta consulta não pode ser {action} porque já foi encerrada.");
        }
    }

    private void EnsureStarted(DateTime nowUtc, string action)
    {
        if (StartsAtUtc > nowUtc)
        {
            throw new BusinessRuleException("appointment.not-started", $"A consulta só pode ser {action} a partir do horário de início.");
        }
    }
}

/// <summary>Dados de agenda de uma consulta (horário em UTC).</summary>
public sealed record AppointmentSchedule(
    Guid ProfessionalUserId,
    DateTime StartsAtUtc,
    int DurationMinutes,
    AppointmentModality Modality,
    decimal Price,
    string? AdministrativeNotes,
    Guid? UnitId = null);
