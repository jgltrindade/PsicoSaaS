using PsicoSaaS.Domain.Common;

namespace PsicoSaaS.Domain.Entities;

/// <summary>
/// Metadados de uma gravação de áudio. Os bytes ficam criptografados em disco, fora do
/// wwwroot, identificados apenas por <see cref="StorageKey"/> (GUID aleatório). O nome original do
/// arquivo não é guardado (poderia conter dados pessoais).
/// </summary>
public class AudioRecording : ITenantOwned
{
    public const int ContentTypeMaxLength = 50;

    private AudioRecording()
    {
        ContentType = string.Empty;
    }

    public AudioRecording(
        Guid organizationId,
        Guid patientId,
        Guid appointmentId,
        Guid authorUserId,
        Guid storageKey,
        string contentType,
        long sizeBytes,
        int? durationSeconds,
        DateTime consentConfirmedAtUtc,
        DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sizeBytes);

        Id = Guid.CreateVersion7();
        OrganizationId = organizationId;
        PatientId = patientId;
        AppointmentId = appointmentId;
        AuthorUserId = authorUserId;
        StorageKey = storageKey;
        ContentType = contentType;
        SizeBytes = sizeBytes;
        DurationSeconds = durationSeconds is > 0 ? durationSeconds : null;
        ConsentConfirmedAtUtc = consentConfirmedAtUtc;
        CreatedAtUtc = nowUtc;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid PatientId { get; private set; }

    public Guid AppointmentId { get; private set; }

    public Guid AuthorUserId { get; private set; }

    public Guid StorageKey { get; private set; }

    public string ContentType { get; private set; }

    /// <summary>Tamanho do áudio original (antes da criptografia).</summary>
    public long SizeBytes { get; private set; }

    public int? DurationSeconds { get; private set; }

    /// <summary>Momento em que o profissional confirmou ciência/autorização da gravação.</summary>
    public DateTime ConsentConfirmedAtUtc { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    /// <summary>Exclusão lógica dos metadados; o arquivo criptografado é removido do disco.</summary>
    public DateTime? DeletedAtUtc { get; private set; }

    public bool IsDeleted => DeletedAtUtc is not null;

    public void MarkDeleted(DateTime nowUtc) => DeletedAtUtc ??= nowUtc;
}
