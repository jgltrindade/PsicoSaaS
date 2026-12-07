using System.ComponentModel.DataAnnotations;
using PsicoSaaS.Domain.Entities;

namespace PsicoSaaS.Application.Clinical;

public static class ClinicalLimits
{
    public const int ContentMaxLength = 50_000;
    public const int AddendumMaxLength = 20_000;
    public const int ReasonMaxLength = 500;
    public const int NextSessionNotesMaxLength = 2_000;
}

public sealed class CreateClinicalRecordRequest
{
    /// <summary>Consulta do atendimento (recomendado). Deve ser do mesmo paciente.</summary>
    public Guid? AppointmentId { get; init; }

    [Required(ErrorMessage = "Escreva o registro do atendimento.")]
    [StringLength(ClinicalLimits.ContentMaxLength, ErrorMessage = "O registro deve ter no máximo {1} caracteres.")]
    public string Content { get; init; } = string.Empty;

    /// <summary>"Para a próxima sessão" (opcional): exibido como "Para lembrar" no atendimento seguinte.</summary>
    [StringLength(ClinicalLimits.NextSessionNotesMaxLength, ErrorMessage = "\"Para a próxima sessão\" deve ter no máximo {1} caracteres.")]
    public string? NextSessionNotes { get; init; }
}

public sealed class UpdateClinicalRecordRequest
{
    [Required(ErrorMessage = "Escreva o registro do atendimento.")]
    [StringLength(ClinicalLimits.ContentMaxLength, ErrorMessage = "O registro deve ter no máximo {1} caracteres.")]
    public string Content { get; init; } = string.Empty;

    /// <summary>"Para a próxima sessão" (opcional): exibido como "Para lembrar" no atendimento seguinte.</summary>
    [StringLength(ClinicalLimits.NextSessionNotesMaxLength, ErrorMessage = "\"Para a próxima sessão\" deve ter no máximo {1} caracteres.")]
    public string? NextSessionNotes { get; init; }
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
    string? NextSessionNotes,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    DateTime? FinalizedAtUtc,
    IReadOnlyList<ClinicalAddendumDto> Addenda,
    ClinicalRecordPermissionsDto Permissions);

/// <summary>Último registro finalizado do paciente antes desta consulta: o "Para lembrar" do atendimento.</summary>
public sealed record ClinicalPreviousSessionDto(
    Guid RecordId,
    Guid? AppointmentId,
    DateTime SessionAtUtc,
    string AuthorName,
    string? NextSessionNotes);

/// <summary>Contexto da tela de atendimento: número da sessão, o que retomar da anterior e a próxima já marcada.</summary>
public sealed record ClinicalSessionContextDto(int SessionNumber, ClinicalPreviousSessionDto? Previous, DateTime? NextAppointmentAtUtc);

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

    Task<ClinicalRecordDto> UpdateDraftAsync(Guid id, string content, string? nextSessionNotes, CancellationToken cancellationToken);

    /// <summary>
    /// Contexto do atendimento: número da sessão (consultas concluídas antes, com o mesmo psicólogo, + 1) e o
    /// último registro finalizado do paciente antes desta consulta. Ler o "Para a próxima sessão" é auditado.
    /// </summary>
    Task<ClinicalSessionContextDto> GetSessionContextAsync(Guid appointmentId, CancellationToken cancellationToken);

    Task<ClinicalRecordDto> FinalizeAsync(Guid id, CancellationToken cancellationToken);

    Task<ClinicalRecordDto> AddAddendumAsync(Guid id, CreateAddendumRequest request, CancellationToken cancellationToken);

    Task<IReadOnlyList<AudioRecordingDto>> ListAudioAsync(Guid appointmentId, CancellationToken cancellationToken);

    Task<AudioRecordingDto> UploadAudioAsync(Guid appointmentId, AudioUpload upload, CancellationToken cancellationToken);

    Task<AudioContent> ReadAudioAsync(Guid audioId, CancellationToken cancellationToken);

    Task DeleteAudioAsync(Guid audioId, CancellationToken cancellationToken);
}
