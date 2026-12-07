using PsicoSaaS.Domain.Entities;

namespace PsicoSaaS.Application.MindMaps;

/// <summary>Vínculo ativo do profissional com o paciente (base do acesso clínico).</summary>
public interface IPatientClinicalAccess
{
    Task<bool> IsAssignedAsync(Guid patientId, Guid professionalUserId, CancellationToken cancellationToken);
}

/// <summary>Escrita do mapa e das imagens da organização ativa.</summary>
public interface IMindMapRepository
{
    Task<PatientMindMap?> FindByPatientAsync(Guid patientId, CancellationToken cancellationToken);

    void Add(PatientMindMap map);

    void AddImage(MindMapImage image);

    Task<MindMapImage?> FindImageAsync(Guid imageId, CancellationToken cancellationToken);
}

/// <summary>Anexos que um mapa do paciente pode referenciar.</summary>
public sealed record MindMapReferences(IReadOnlySet<Guid> AudioIds, IReadOnlySet<Guid> RecordIds, IReadOnlySet<Guid> ImageIds);

public interface IMindMapQueries
{
    Task<MindMapMaterialDto> GetMaterialAsync(Guid patientId, CancellationToken cancellationToken);

    /// <summary>Áudios não excluídos, registros finalizados e imagens do próprio paciente.</summary>
    Task<MindMapReferences> GetReferencesAsync(Guid patientId, CancellationToken cancellationToken);

    Task<string?> GetUserNameAsync(Guid userId, CancellationToken cancellationToken);
}
