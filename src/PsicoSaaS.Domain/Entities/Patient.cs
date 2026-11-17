using PsicoSaaS.Domain.Common;
using PsicoSaaS.Domain.Enums;

namespace PsicoSaaS.Domain.Entities;

/// <summary>
/// Dados administrativos do paciente. Nenhum campo clínico fica nesta entidade: registros
/// clínicos são entidades próprias, criptografadas e com autorização específica.
/// Nome e telefone ficam em texto simples para busca e contato (limitação documentada).
/// </summary>
public class Patient : ITenantOwned
{
    public const int FullNameMaxLength = 200;
    public const int PhoneMaxLength = 11;
    public const int EmailMaxLength = 256;
    public const int CpfLength = 11;
    public const int AdministrativeNotesMaxLength = 1000;

    private readonly List<PatientProfessionalAssignment> _assignments = [];

    private Patient()
    {
        FullName = string.Empty;
        Phone = string.Empty;
    }

    public Patient(Guid organizationId, PatientData data, DateTime nowUtc)
    {
        if (organizationId == Guid.Empty)
        {
            throw new ArgumentException("OrganizationId é obrigatório.", nameof(organizationId));
        }

        Id = Guid.CreateVersion7();
        OrganizationId = organizationId;
        FullName = string.Empty;
        Phone = string.Empty;
        Status = PatientStatus.Active;
        CreatedAtUtc = nowUtc;
        Apply(data, nowUtc);
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public string FullName { get; private set; }

    public DateOnly? BirthDate { get; private set; }

    /// <summary>DDD + número, somente dígitos (10 ou 11).</summary>
    public string Phone { get; private set; }

    public string? Email { get; private set; }

    /// <summary>11 dígitos, sem formatação. Único por organização quando informado.</summary>
    public string? Cpf { get; private set; }

    public string? EmergencyContactName { get; private set; }

    public string? EmergencyContactPhone { get; private set; }

    /// <summary>Observações administrativas (ex.: preferência de horário). Nunca conteúdo clínico.</summary>
    public string? AdministrativeNotes { get; private set; }

    public PatientStatus Status { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public DateTime UpdatedAtUtc { get; private set; }

    public IReadOnlyCollection<PatientProfessionalAssignment> Assignments => _assignments.AsReadOnly();

    public void Update(PatientData data, PatientStatus status, DateTime nowUtc)
    {
        Status = status;
        Apply(data, nowUtc);
    }

    private void Apply(PatientData data, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentException.ThrowIfNullOrWhiteSpace(data.FullName);
        ArgumentException.ThrowIfNullOrWhiteSpace(data.Phone);

        FullName = data.FullName.Trim();
        BirthDate = data.BirthDate;
        Phone = data.Phone;
        Email = Normalize(data.Email);
        Cpf = Normalize(data.Cpf);
        EmergencyContactName = Normalize(data.EmergencyContactName);
        EmergencyContactPhone = Normalize(data.EmergencyContactPhone);
        AdministrativeNotes = Normalize(data.AdministrativeNotes);
        UpdatedAtUtc = nowUtc;
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>Dados já validados e normalizados (telefone e CPF somente dígitos).</summary>
public sealed record PatientData(
    string FullName,
    DateOnly? BirthDate,
    string Phone,
    string? Email,
    string? Cpf,
    string? EmergencyContactName,
    string? EmergencyContactPhone,
    string? AdministrativeNotes);
