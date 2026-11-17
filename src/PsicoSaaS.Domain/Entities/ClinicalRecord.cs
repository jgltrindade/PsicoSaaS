using PsicoSaaS.Domain.Common;
using PsicoSaaS.Domain.Exceptions;

namespace PsicoSaaS.Domain.Entities;

public enum ClinicalRecordStatus
{
    Draft = 1,
    Finalized = 2,
}

/// <summary>
/// Registro clínico (evolução). O conteúdo chega aqui já protegido (criptografado) pela camada
/// de infraestrutura: o domínio nunca manipula texto clínico em claro. Registros finalizados não
/// são sobrescritos nem excluídos; correções viram <see cref="ClinicalRecordAddendum"/>.
/// </summary>
public class ClinicalRecord : ITenantOwned
{
    private readonly List<ClinicalRecordAddendum> _addenda = [];

    private ClinicalRecord()
    {
        ContentProtected = string.Empty;
    }

    public ClinicalRecord(Guid organizationId, Guid patientId, Guid? appointmentId, Guid authorUserId, string contentProtected, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentProtected);

        Id = Guid.CreateVersion7();
        OrganizationId = organizationId;
        PatientId = patientId;
        AppointmentId = appointmentId;
        AuthorUserId = authorUserId;
        ContentProtected = contentProtected;
        Status = ClinicalRecordStatus.Draft;
        CreatedAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid PatientId { get; private set; }

    public Guid? AppointmentId { get; private set; }

    public Guid AuthorUserId { get; private set; }

    /// <summary>Payload do ASP.NET Core Data Protection (purpose PsicoSaaS.ClinicalText.v1).</summary>
    public string ContentProtected { get; private set; }

    public ClinicalRecordStatus Status { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public DateTime UpdatedAtUtc { get; private set; }

    public DateTime? FinalizedAtUtc { get; private set; }

    public IReadOnlyCollection<ClinicalRecordAddendum> Addenda => _addenda.AsReadOnly();

    public void UpdateDraft(string contentProtected, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentProtected);
        EnsureDraft();
        ContentProtected = contentProtected;
        UpdatedAtUtc = nowUtc;
    }

    public void Finalize(DateTime nowUtc)
    {
        EnsureDraft();
        Status = ClinicalRecordStatus.Finalized;
        FinalizedAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
    }

    public ClinicalRecordAddendum AddAddendum(Guid authorUserId, string contentProtected, string reasonProtected, DateTime nowUtc)
    {
        if (Status != ClinicalRecordStatus.Finalized)
        {
            throw new BusinessRuleException("clinical.addendum-draft", "Adendos são usados apenas em registros finalizados. Edite o rascunho diretamente.");
        }

        var addendum = new ClinicalRecordAddendum(OrganizationId, Id, authorUserId, contentProtected, reasonProtected, nowUtc);
        _addenda.Add(addendum);
        return addendum;
    }

    private void EnsureDraft()
    {
        if (Status != ClinicalRecordStatus.Draft)
        {
            throw new BusinessRuleException("clinical.finalized", "Registro finalizado não pode ser alterado. Registre um adendo com a justificativa.");
        }
    }
}

/// <summary>Correção/complemento de um registro finalizado. Conteúdo e justificativa protegidos.</summary>
public class ClinicalRecordAddendum : ITenantOwned
{
    private ClinicalRecordAddendum()
    {
        ContentProtected = string.Empty;
        ReasonProtected = string.Empty;
    }

    internal ClinicalRecordAddendum(Guid organizationId, Guid clinicalRecordId, Guid authorUserId, string contentProtected, string reasonProtected, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentProtected);
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonProtected);

        Id = Guid.CreateVersion7();
        OrganizationId = organizationId;
        ClinicalRecordId = clinicalRecordId;
        AuthorUserId = authorUserId;
        ContentProtected = contentProtected;
        ReasonProtected = reasonProtected;
        CreatedAtUtc = nowUtc;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid ClinicalRecordId { get; private set; }

    public Guid AuthorUserId { get; private set; }

    public string ContentProtected { get; private set; }

    /// <summary>A justificativa também é protegida: pode mencionar informação clínica.</summary>
    public string ReasonProtected { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }
}
