using System.ComponentModel.DataAnnotations;

namespace PsicoSaaS.Application.MindMaps;

public static class MindMapLimits
{
    public const int MaxNodes = 200;
    public const int MaxEdges = 400;
    public const int MaxIdLength = 40;
    public const int MaxTitleLength = 120;
    public const int MaxTextLength = 2_000;
    public const int MaxLabelLength = 60;
    public const double MaxCoordinate = 100_000;
    public const long MaxImageBytes = 5L * 1024 * 1024;
}

/// <summary>Tipos de bloco do mapa.</summary>
public static class MindMapNodeKinds
{
    /// <summary>Tema central (destaque).</summary>
    public const string Focus = "focus";

    public const string Note = "note";

    /// <summary>Áudio de um atendimento do paciente (<c>audioId</c>).</summary>
    public const string Audio = "audio";

    /// <summary>Imagem enviada ao mapa (<c>imageId</c>).</summary>
    public const string Image = "image";

    /// <summary>Trecho de um registro clínico finalizado do paciente (<c>recordId</c> + texto).</summary>
    public const string Excerpt = "excerpt";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal) { Focus, Note, Audio, Image, Excerpt };
}

public static class MindMapColors
{
    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal) { "yellow", "blue", "green", "pink", "gray" };
}

public sealed record MindMapNodeDto(
    string Id,
    string Kind,
    double X,
    double Y,
    string? Title,
    string? Text,
    string? Color,
    Guid? AudioId,
    Guid? ImageId,
    Guid? RecordId);

public sealed record MindMapEdgeDto(string Id, string From, string To, string? Label);

/// <summary>Documento do mapa. <c>Version</c> 0 = ainda não existe.</summary>
public sealed record MindMapDto(
    int Version,
    IReadOnlyList<MindMapNodeDto> Nodes,
    IReadOnlyList<MindMapEdgeDto> Edges,
    DateTime? UpdatedAtUtc,
    string? UpdatedByName);

public sealed class SaveMindMapRequest
{
    /// <summary>Versão lida (0 para um mapa novo). Divergente da atual → 409.</summary>
    [Range(0, int.MaxValue, ErrorMessage = "Versão inválida.")]
    public int Version { get; init; }

    [Required(ErrorMessage = "Informe os blocos do mapa.")]
    public IReadOnlyList<MindMapNodeDto> Nodes { get; init; } = [];

    [Required(ErrorMessage = "Informe as conexões do mapa.")]
    public IReadOnlyList<MindMapEdgeDto> Edges { get; init; } = [];
}

/// <summary>Material dos atendimentos que pode ser anexado ao mapa.</summary>
public sealed record MindMapMaterialDto(
    IReadOnlyList<MindMapRecordOptionDto> Records,
    IReadOnlyList<MindMapAudioOptionDto> Audios,
    IReadOnlyList<MindMapImageDto> Images);

/// <summary>Registro clínico finalizado (rascunhos nunca entram no mapa compartilhado).</summary>
public sealed record MindMapRecordOptionDto(Guid Id, Guid? AppointmentId, DateTime? AppointmentStartsAtUtc, DateTime CreatedAtUtc, string AuthorName);

public sealed record MindMapAudioOptionDto(Guid Id, Guid AppointmentId, DateTime AppointmentStartsAtUtc, int? DurationSeconds, string AuthorName);

public sealed record MindMapImageDto(Guid Id, string ContentType, long SizeBytes, DateTime CreatedAtUtc);

/// <summary>Imagem já validada (tipo pelo conteúdo e tamanho), pronta para ser protegida.</summary>
public sealed record MindMapImageUpload(byte[] Content, string ContentType);

public sealed record MindMapImageContent(byte[] Content, string ContentType);

/// <summary>
/// Mapa mental clínico do paciente. Mesmo sigilo do prontuário: papel Psychologist e vínculo ativo
/// com o paciente; conteúdo criptografado; leituras e alterações auditadas sem conteúdo.
/// </summary>
public interface IMindMapService
{
    Task<MindMapDto> GetAsync(Guid patientId, CancellationToken cancellationToken);

    Task<MindMapDto> SaveAsync(Guid patientId, SaveMindMapRequest request, CancellationToken cancellationToken);

    Task<MindMapMaterialDto> GetMaterialAsync(Guid patientId, CancellationToken cancellationToken);

    Task<MindMapImageDto> UploadImageAsync(Guid patientId, MindMapImageUpload upload, CancellationToken cancellationToken);

    Task<MindMapImageContent> ReadImageAsync(Guid imageId, CancellationToken cancellationToken);
}
