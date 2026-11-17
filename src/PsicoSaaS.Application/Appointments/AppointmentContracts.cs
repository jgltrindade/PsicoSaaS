using System.ComponentModel.DataAnnotations;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;

namespace PsicoSaaS.Application.Appointments;

/// <summary>Intervalo da agenda (instantes com fuso; o frontend envia UTC). Máximo de 62 dias.</summary>
public sealed class AppointmentRangeQuery
{
    public const int MaxRangeDays = 62;

    [Required(ErrorMessage = "Informe o início do período.")]
    public DateTimeOffset? From { get; init; }

    [Required(ErrorMessage = "Informe o fim do período.")]
    public DateTimeOffset? To { get; init; }

    public Guid? ProfessionalUserId { get; init; }

    public Guid? PatientId { get; init; }
}

public class ScheduleAppointmentRequest
{
    [Required(ErrorMessage = "Informe o psicólogo.")]
    public Guid? ProfessionalUserId { get; init; }

    /// <summary>Início com fuso horário (ex.: 2026-11-20T14:00:00-03:00).</summary>
    [Required(ErrorMessage = "Informe a data e o horário.")]
    public DateTimeOffset? StartsAt { get; init; }

    [Range(Appointment.MinDurationMinutes, Appointment.MaxDurationMinutes, ErrorMessage = "A duração deve ficar entre {1} e {2} minutos.")]
    public int DurationMinutes { get; init; } = 50;

    [Required(ErrorMessage = "Informe a modalidade.")]
    public AppointmentModality? Modality { get; init; }

    [Range(typeof(decimal), "0", "100000", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true, ErrorMessage = "Informe um valor entre R$ 0,00 e R$ 100.000,00.")]
    public decimal Price { get; init; }

    [StringLength(Appointment.AdministrativeNotesMaxLength, ErrorMessage = "As observações devem ter no máximo {1} caracteres.")]
    public string? AdministrativeNotes { get; init; }

    /// <summary>Unidade de atendimento (opcional; deve estar ativa na organização).</summary>
    public Guid? UnitId { get; init; }
}

public sealed class CreateAppointmentRequest : ScheduleAppointmentRequest
{
    [Required(ErrorMessage = "Informe o paciente.")]
    public Guid? PatientId { get; init; }
}

public sealed class UpdateAppointmentRequest : ScheduleAppointmentRequest
{
}

public sealed class CancelAppointmentRequest
{
    [Required(ErrorMessage = "Informe o motivo do cancelamento.")]
    [StringLength(Appointment.CancellationReasonMaxLength, MinimumLength = 3, ErrorMessage = "O motivo deve ter entre {2} e {1} caracteres.")]
    public string Reason { get; init; } = string.Empty;
}

/// <summary>CanAccessClinical: o próprio psicólogo da consulta pode abrir o atendimento (prontuário e áudio).</summary>
public sealed record AppointmentPermissionsDto(bool CanEdit, bool CanChangeStatus, bool CanAccessClinical);

public sealed record AppointmentDto(
    Guid Id,
    Guid PatientId,
    string PatientName,
    Guid ProfessionalUserId,
    string ProfessionalName,
    DateTime StartsAtUtc,
    DateTime EndsAtUtc,
    int DurationMinutes,
    AppointmentModality Modality,
    AppointmentStatus Status,
    decimal Price,
    string? AdministrativeNotes,
    string? CancellationReason,
    Guid? UnitId,
    string? UnitName,
    AppointmentPermissionsDto Permissions);

public interface IAppointmentService
{
    Task<IReadOnlyList<AppointmentDto>> ListAsync(AppointmentRangeQuery query, CancellationToken cancellationToken);

    /// <summary>Histórico de consultas de um paciente visível ao usuário (mais recentes primeiro).</summary>
    Task<PagedResult<AppointmentDto>> ListForPatientAsync(Guid patientId, int? page, int? pageSize, CancellationToken cancellationToken);

    Task<AppointmentDto> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<AppointmentDto> CreateAsync(CreateAppointmentRequest request, CancellationToken cancellationToken);

    Task<AppointmentDto> UpdateAsync(Guid id, UpdateAppointmentRequest request, CancellationToken cancellationToken);

    Task<AppointmentDto> ConfirmAsync(Guid id, CancellationToken cancellationToken);

    Task<AppointmentDto> CancelAsync(Guid id, string reason, CancellationToken cancellationToken);

    Task<AppointmentDto> CompleteAsync(Guid id, CancellationToken cancellationToken);

    Task<AppointmentDto> MarkNoShowAsync(Guid id, CancellationToken cancellationToken);
}
