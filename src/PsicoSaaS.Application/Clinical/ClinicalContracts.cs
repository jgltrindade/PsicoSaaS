using System.ComponentModel.DataAnnotations;
using PsicoSaaS.Domain.Entities;

namespace PsicoSaaS.Application.Clinical;

public static class ClinicalLimits
{
    public const int ContentMaxLength = 50_000;
    public const int AddendumMaxLength = 20_000;
    public const int ReasonMaxLength = 500;
}

public sealed class CreateClinicalRecordRequest
{
    /// <summary>Consulta do atendimento (recomendado). Deve ser do mesmo paciente.</summary>
    public Guid? AppointmentId { get; init; }

    [Required(ErrorMessage = "Escreva o registro do atendimento.")]
    [StringLength(ClinicalLimits.ContentMaxLength, ErrorMessage = "O registro deve ter no máximo {1} caracteres.")]
    public string Content { get; init; } = string.Empty;
}

public sealed class UpdateClinicalRecordRequest
{
    [Required(ErrorMessage = "Escreva o registro do atendimento.")]
    [StringLength(ClinicalLimits.ContentMaxLength, ErrorMessage = "O registro deve ter no máximo {1} caracteres.")]
    public string Content { get; init; } = string.Empty;
}

public sealed class CreateAddendumRequest
{
    [Required(ErrorMessage = "Escreva o adendo.")]
    [StringLength(ClinicalLimits.AddendumMaxLength, ErrorMessage = "O adendo deve ter no máximo {1} caracteres.")]
    public string Content { get; init; } = string.Empty;

    [Required(ErrorMessage = "Informe a justificativa.")]
    [StringLength(ClinicalLimits.ReasonMaxLength, MinimumLength = 3, ErrorMessage = "A justificativa deve ter entre {2} e {1} caracteres.")]
    public string Reason { get; init; } = string.Empty;
}

public sealed record ClinicalRecordSummaryDto(
    Guid Id,
    Guid? AppointmentId,
    DateTime? AppointmentStartsAtUtc,
    Guid AuthorUserId,
    string AuthorName,
    ClinicalRecordStatus Status,
    DateTime CreatedAtUtc,
    DateTime? FinalizedAtUtc,
    int AddendaCount);

public sealed record ClinicalAddendumDto(Guid Id, string AuthorName, string Content, string Reason, DateTime CreatedAtUtc);

public sealed record ClinicalRecordPermissionsDto(bool CanEdit, bool CanFinalize, bool CanAddAddendum);

public sealed record ClinicalRecordDto(
    Guid Id,
    Guid PatientId,
    string PatientName,
    Guid? AppointmentId,
    Guid AuthorUserId,
    string AuthorName,
    ClinicalRecordStatus Status,
    string Content,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    DateTime? FinalizedAtUtc,
    IReadOnlyList<ClinicalAddendumDto> Addenda,
    ClinicalRecordPermissionsDto Permissions);

public sealed record AudioRecordingDto(
    Guid Id,
    Guid AppointmentId,
    string AuthorName,
    string ContentType,
    long SizeBytes,
    int? DurationSeconds,
    DateTime ConsentConfirmedAtUtc,
    DateTime CreatedAtUtc,
    bool CanDelete);

/// <summary>Áudio já validado, pronto para ser protegido e gravado.</summary>
public sealed record AudioUpload(byte[] Content, string ContentType, int? DurationSeconds, bool ConsentConfirmed);

public sealed record AudioContent(byte[] Content, string ContentType);

/// <summary>
/// Prontuário e áudio. Toda operação exige papel Psychologist e vínculo ativo com o paciente;
/// rascunhos são visíveis e editáveis apenas pelo autor; leituras de conteúdo são auditadas.
/// </summary>
public interface IClinicalRecordService
{
    Task<IReadOnlyList<ClinicalRecordSummaryDto>> ListForPatientAsync(Guid patientId, CancellationToken cancellationToken);

    Task<ClinicalRecordDto> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Registro da consulta, ou <c>null</c> se ainda não existe.</summary>
    Task<ClinicalRecordDto?> GetForAppointmentAsync(Guid appointmentId, CancellationToken cancellationToken);

    Task<ClinicalRecordDto> CreateAsync(Guid patientId, CreateClinicalRecordRequest request, CancellationToken cancellationToken);

    Task<ClinicalRecordDto> UpdateDraftAsync(Guid id, string content, CancellationToken cancellationToken);

    Task<ClinicalRecordDto> FinalizeAsync(Guid id, CancellationToken cancellationToken);

    Task<ClinicalRecordDto> AddAddendumAsync(Guid id, CreateAddendumRequest request, CancellationToken cancellationToken);

    Task<IReadOnlyList<AudioRecordingDto>> ListAudioAsync(Guid appointmentId, CancellationToken cancellationToken);

    Task<AudioRecordingDto> UploadAudioAsync(Guid appointmentId, AudioUpload upload, CancellationToken cancellationToken);

    Task<AudioContent> ReadAudioAsync(Guid audioId, CancellationToken cancellationToken);

    Task DeleteAudioAsync(Guid audioId, CancellationToken cancellationToken);
}
