using PsicoSaaS.Domain.Common;

namespace PsicoSaaS.Domain.Entities;

/// <summary>
/// Mapa mental clínico do paciente (um por paciente na organização), compartilhado pelos psicólogos
/// vinculados. O conteúdo — blocos, posições, conexões e referências a anexos — é um documento JSON
/// criptografado com Data Protection, como o prontuário. <see cref="Version"/> é o token de
/// concorrência: cada gravação parte da versão lida e falha se outra pessoa salvou antes.
/// </summary>
public class PatientMindMap : ITenantOwned
{
    private PatientMindMap()
    {
        ContentProtected = string.Empty;
    }

    public PatientMindMap(Guid organizationId, Guid patientId, string contentProtected, Guid userId, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentProtected);

        Id = Guid.CreateVersion7();
        OrganizationId = organizationId;
        PatientId = patientId;
        ContentProtected = contentProtected;
        Version = 1;
        CreatedAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
        UpdatedByUserId = userId;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid PatientId { get; private set; }

    /// <summary>Documento do mapa protegido (texto Base64Url do Data Protection).</summary>
    public string ContentProtected { get; private set; }

    public int Version { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }

    public DateTime UpdatedAtUtc { get; private set; }

    public Guid UpdatedByUserId { get; private set; }

    /// <summary>Substitui o documento inteiro e avança a versão.</summary>
    public void Replace(string contentProtected, Guid userId, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentProtected);
        ContentProtected = contentProtected;
        Version++;
        UpdatedAtUtc = nowUtc;
        UpdatedByUserId = userId;
    }
}

/// <summary>
/// Imagem anexada ao mapa mental (ex.: desenho feito na sessão). Os bytes ficam criptografados no
/// banco (purpose próprio do Data Protection) e só saem descriptografados por endpoint autorizado.
/// </summary>
public class MindMapImage : ITenantOwned
{
    public const int ContentTypeMaxLength = 50;

    private MindMapImage()
    {
        ContentProtected = [];
        ContentType = string.Empty;
    }

    public MindMapImage(Guid organizationId, Guid patientId, byte[] contentProtected, string contentType, long sizeBytes, Guid uploadedByUserId, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(contentProtected);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

        Id = Guid.CreateVersion7();
        OrganizationId = organizationId;
        PatientId = patientId;
        ContentProtected = contentProtected;
        ContentType = contentType;
        SizeBytes = sizeBytes;
        UploadedByUserId = uploadedByUserId;
        CreatedAtUtc = nowUtc;
    }

    public Guid Id { get; private set; }

    public Guid OrganizationId { get; private set; }

    public Guid PatientId { get; private set; }

    public byte[] ContentProtected { get; private set; }

    public string ContentType { get; private set; }

    /// <summary>Tamanho do arquivo original (antes da proteção).</summary>
    public long SizeBytes { get; private set; }

    public Guid UploadedByUserId { get; private set; }

    public DateTime CreatedAtUtc { get; private set; }
}
