using System.ComponentModel.DataAnnotations;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;

namespace PsicoSaaS.Application.Patients;

public sealed class PatientListQuery
{
    /// <summary>Busca por nome ou telefone (somente dígitos são comparados no telefone).</summary>
    [StringLength(100)]
    public string? Search { get; init; }

    public PatientStatus? Status { get; init; }

    /// <summary>Restringe aos pacientes vinculados a um psicólogo da organização.</summary>
    public Guid? ProfessionalUserId { get; init; }

    /// <summary>Só pacientes sem psicólogo com vínculo ativo (ignorado com <see cref="ProfessionalUserId"/>).</summary>
    public bool? Unassigned { get; init; }

    /// <summary>Filtro rápido da lista (combina com busca, situação e psicólogo).</summary>
    public PatientListFilter? Filter { get; init; }

    public PatientListSort? Sort { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }
}

/// <summary>Filtros rápidos. As datas seguem o calendário de São Paulo; as consultas, a visibilidade da agenda.</summary>
public enum PatientListFilter
{
    /// <summary>Próxima consulta (agendada ou confirmada, ainda não terminada) hoje.</summary>
    Today = 1,

    /// <summary>Próxima consulta de hoje até daqui a 6 dias.</summary>
    Next7Days = 2,

    /// <summary>Ativo, com psicólogo vinculado e sem consulta futura agendada ou confirmada.</summary>
    NoReturn = 3,

    /// <summary>Com cobrança vencida (somente papéis financeiros).</summary>
    Overdue = 4,

    /// <summary>Cadastrado nos últimos 30 dias.</summary>
    New = 5,
}

public enum PatientListSort
{
    Name = 1,

    /// <summary>Próxima consulta mais cedo primeiro; quem não tem fica no fim.</summary>
    NextAppointment = 2,

    /// <summary>Consulta realizada mais recente primeiro; quem não tem fica no fim.</summary>
    LastAppointment = 3,
}

/// <summary>Situação do acompanhamento, derivada na leitura.</summary>
public enum PatientFollowUp
{
    Scheduled = 1,
    NoReturn = 2,
    NoProfessional = 3,
    Inactive = 4,
}

/// <summary>Ritmo estimado pelo intervalo mediano entre as últimas consultas realizadas.</summary>
public enum PatientRhythm
{
    Weekly = 1,
    Biweekly = 2,
    Monthly = 3,
}

public class SavePatientRequest
{
    [Required(ErrorMessage = "Informe o nome completo.")]
    [StringLength(Patient.FullNameMaxLength, MinimumLength = 3, ErrorMessage = "O nome deve ter entre {2} e {1} caracteres.")]
    public string FullName { get; init; } = string.Empty;

    [BirthDate]
    public DateOnly? BirthDate { get; init; }

    [Required(ErrorMessage = "Informe o telefone.")]
    [BrazilianPhone]
    public string Phone { get; init; } = string.Empty;

    [EmailAddress(ErrorMessage = "Informe um e-mail válido.")]
    [StringLength(Patient.EmailMaxLength, ErrorMessage = "O e-mail deve ter no máximo {1} caracteres.")]
    public string? Email { get; init; }

    [Cpf]
    public string? Cpf { get; init; }

    [StringLength(Patient.FullNameMaxLength, ErrorMessage = "O nome do contato deve ter no máximo {1} caracteres.")]
    public string? EmergencyContactName { get; init; }

    [BrazilianPhone]
    public string? EmergencyContactPhone { get; init; }

    [StringLength(Patient.AdministrativeNotesMaxLength, ErrorMessage = "As observações devem ter no máximo {1} caracteres.")]
    public string? AdministrativeNotes { get; init; }
}

public sealed class CreatePatientRequest : SavePatientRequest
{
    /// <summary>
    /// Psicólogos a vincular no cadastro (exige permissão de gerenciar vínculos). Quem cadastra
    /// com papel Psychologist é vinculado automaticamente.
    /// </summary>
    public IReadOnlyList<Guid> ProfessionalUserIds { get; init; } = [];
}

public sealed class UpdatePatientRequest : SavePatientRequest
{
    [Required(ErrorMessage = "Informe a situação do paciente.")]
    public PatientStatus? Status { get; init; }
}

public sealed class AssignProfessionalRequest
{
    [Required(ErrorMessage = "Informe o psicólogo.")]
    public Guid? ProfessionalUserId { get; init; }
}

public sealed record ProfessionalDto(Guid UserId, string FullName);

/// <summary>
/// Item da lista. Datas de consulta vêm da agenda visível ao usuário (psicólogo: só as próprias);
/// <paramref name="Balance"/> só para papéis financeiros. Nenhum dado clínico.
/// </summary>
/// <param name="IsNew">Cadastrado nos últimos 30 dias.</param>
/// <param name="LastCompletedAtUtc">Início da consulta realizada mais recente.</param>
/// <param name="MissedSinceLast">Falta ou cancelamento mais recente depois da última consulta realizada (até 60 dias).</param>
public sealed record PatientListItemDto(
    Guid Id,
    string FullName,
    string Phone,
    string? Email,
    PatientStatus Status,
    IReadOnlyList<ProfessionalDto> Professionals,
    bool IsNew,
    PatientFollowUp FollowUp,
    PatientNextAppointmentDto? NextAppointment,
    DateTime? LastCompletedAtUtc,
    PatientMissedAppointmentDto? MissedSinceLast,
    PatientRhythm? Rhythm,
    PatientBalanceDto? Balance);

/// <param name="SessionNumber">Consultas realizadas com o mesmo profissional antes desta + 1.</param>
public sealed record PatientNextAppointmentDto(Guid AppointmentId, DateTime StartsAtUtc, Guid ProfessionalUserId, int SessionNumber);

/// <param name="Status">NoShow (falta) ou Cancelled (desmarcada).</param>
public sealed record PatientMissedAppointmentDto(DateTime StartsAtUtc, AppointmentStatus Status);

/// <summary>Saldos em aberto: vencido (vencimento antes de hoje) e a vencer.</summary>
public sealed record PatientBalanceDto(decimal Overdue, decimal Upcoming);

/// <summary>
/// Contagens do topo da lista, no mesmo escopo dela. <paramref name="Overdue"/> e
/// <paramref name="OverdueAmount"/> só para papéis financeiros.
/// </summary>
public sealed record PatientSummaryDto(
    int Total,
    int Active,
    int Inactive,
    int Today,
    int Next7Days,
    int NoReturn,
    int NoReturnOver30Days,
    int New,
    int NoProfessional,
    int? Overdue,
    decimal? OverdueAmount);

/// <summary>CanAccessClinical: psicólogo com vínculo ativo (prontuário e áudio).</summary>
public sealed record PatientPermissionsDto(bool CanEdit, bool CanManageAssignments, bool CanAccessClinical);

public sealed record PatientDetailDto(
    Guid Id,
    string FullName,
    DateOnly? BirthDate,
    string Phone,
    string? Email,
    string? Cpf,
    string? EmergencyContactName,
    string? EmergencyContactPhone,
    string? AdministrativeNotes,
    PatientStatus Status,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    IReadOnlyList<ProfessionalDto> Professionals,
    PatientPermissionsDto Permissions);

public interface IPatientService
{
    Task<PagedResult<PatientListItemDto>> ListAsync(PatientListQuery query, CancellationToken cancellationToken);

    Task<PatientSummaryDto> GetSummaryAsync(Guid? professionalUserId, CancellationToken cancellationToken);

    Task<PatientDetailDto> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<PatientDetailDto> CreateAsync(CreatePatientRequest request, CancellationToken cancellationToken);

    Task<PatientDetailDto> UpdateAsync(Guid id, UpdatePatientRequest request, CancellationToken cancellationToken);

    Task<PatientDetailDto> AssignProfessionalAsync(Guid id, Guid professionalUserId, CancellationToken cancellationToken);

    Task<PatientDetailDto> UnassignProfessionalAsync(Guid id, Guid professionalUserId, CancellationToken cancellationToken);
}
