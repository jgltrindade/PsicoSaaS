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

    public int? Page { get; init; }

    public int? PageSize { get; init; }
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

public sealed record PatientListItemDto(
    Guid Id,
    string FullName,
    string Phone,
    string? Email,
    PatientStatus Status,
    IReadOnlyList<ProfessionalDto> Professionals);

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

    Task<PatientDetailDto> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<PatientDetailDto> CreateAsync(CreatePatientRequest request, CancellationToken cancellationToken);

    Task<PatientDetailDto> UpdateAsync(Guid id, UpdatePatientRequest request, CancellationToken cancellationToken);

    Task<PatientDetailDto> AssignProfessionalAsync(Guid id, Guid professionalUserId, CancellationToken cancellationToken);

    Task<PatientDetailDto> UnassignProfessionalAsync(Guid id, Guid professionalUserId, CancellationToken cancellationToken);
}
