using System.Text.Json;
using PsicoSaaS.Application.Abstractions;
using PsicoSaaS.Application.Authorization;
using PsicoSaaS.Domain.Entities;
using PsicoSaaS.Domain.Enums;
using PsicoSaaS.Domain.Exceptions;

namespace PsicoSaaS.Application.MindMaps;

/// <summary>
/// Mapa mental do paciente (ADR-029). Regras:
/// <list type="bullet">
/// <item>Somente psicólogo com vínculo ativo com o paciente (403 para outros papéis; 404 sem vínculo).</item>
/// <item>Documento inteiro criptografado; gravação com a versão lida (outra gravação no meio → 409).</item>
/// <item>Anexos só do próprio paciente: áudios, registros finalizados e imagens enviadas ao mapa.</item>
/// <item>Auditoria de leitura, alteração e imagens, sem conteúdo.</item>
/// </list>
/// </summary>
public sealed class MindMapUseCases(
    IMindMapRepository maps,
    IMindMapQueries queries,
    IPatientClinicalAccess clinicalAccess,
    IClinicalDataProtector protector,
    IUnitOfWork unitOfWork,
    ITenantContext tenantContext,
    IAuditLogger auditLogger,
    TimeProvider timeProvider) : IMindMapService
{
    private const string ConflictMessage = "O mapa foi alterado em outra janela ou por outro psicólogo. Recarregue para ver a versão mais recente.";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record StoredDocument(IReadOnlyList<MindMapNodeDto> Nodes, IReadOnlyList<MindMapEdgeDto> Edges);

    public async Task<MindMapDto> GetAsync(Guid patientId, CancellationToken cancellationToken)
    {
        await EnsureClinicalAccessAsync(patientId, cancellationToken);
        var map = await maps.FindByPatientAsync(patientId, cancellationToken);

        auditLogger.Record("clinical.mindmap.viewed", nameof(PatientMindMap), map?.Id.ToString() ?? patientId.ToString());
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return map is null ? new MindMapDto(0, [], [], null, null) : await ToDtoAsync(map, cancellationToken);
    }

    public async Task<MindMapDto> SaveAsync(Guid patientId, SaveMindMapRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var tenant = await EnsureClinicalAccessAsync(patientId, cancellationToken);
        MindMapValidator.Validate(request, await queries.GetReferencesAsync(patientId, cancellationToken));

        var content = protector.ProtectText(JsonSerializer.Serialize(new StoredDocument(request.Nodes, request.Edges), Json));
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var map = await maps.FindByPatientAsync(patientId, cancellationToken);

        if (map is null)
        {
            if (request.Version != 0)
            {
                throw new ConcurrencyConflictException(ConflictMessage);
            }

            map = new PatientMindMap(tenant.OrganizationId, patientId, content, tenant.UserId, now);
            maps.Add(map);
        }
        else
        {
            if (request.Version != map.Version)
            {
                throw new ConcurrencyConflictException(ConflictMessage);
            }

            map.Replace(content, tenant.UserId, now);
        }

        auditLogger.Record("clinical.mindmap.updated", nameof(PatientMindMap), map.Id.ToString(),
            new { Nodes = request.Nodes.Count, Edges = request.Edges.Count, map.Version });

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException ex)
        {
            throw new ConcurrencyConflictException(ConflictMessage, ex);
        }
        catch (UniqueConstraintViolationException ex) when (ex.ConstraintName == UniqueConstraints.MindMapPerPatient)
        {
            // Dois psicólogos criando o primeiro mapa ao mesmo tempo: o segundo recarrega.
            throw new ConcurrencyConflictException(ConflictMessage, ex);
        }

        return await ToDtoAsync(map, cancellationToken);
    }

    public async Task<MindMapMaterialDto> GetMaterialAsync(Guid patientId, CancellationToken cancellationToken)
    {
        await EnsureClinicalAccessAsync(patientId, cancellationToken);
        return await queries.GetMaterialAsync(patientId, cancellationToken);
    }

    public async Task<MindMapImageDto> UploadImageAsync(Guid patientId, MindMapImageUpload upload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(upload);
        var tenant = await EnsureClinicalAccessAsync(patientId, cancellationToken);

        if (upload.Content.LongLength is 0 or > MindMapLimits.MaxImageBytes)
        {
            throw new BusinessRuleException("mindmap.image-size", $"A imagem deve ter até {MindMapLimits.MaxImageBytes / (1024 * 1024)} MB.");
        }

        var image = new MindMapImage(tenant.OrganizationId, patientId, protector.ProtectAttachment(upload.Content), upload.ContentType,
            upload.Content.LongLength, tenant.UserId, timeProvider.GetUtcNow().UtcDateTime);
        maps.AddImage(image);
        auditLogger.Record("clinical.mindmap.image-uploaded", nameof(MindMapImage), image.Id.ToString(), new { image.SizeBytes, image.ContentType });
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return new MindMapImageDto(image.Id, image.ContentType, image.SizeBytes, image.CreatedAtUtc);
    }

    public async Task<MindMapImageContent> ReadImageAsync(Guid imageId, CancellationToken cancellationToken)
    {
        EnsurePsychologist();
        var image = await maps.FindImageAsync(imageId, cancellationToken) ?? throw new NotFoundException("Imagem não encontrada.");
        await EnsureClinicalAccessAsync(image.PatientId, cancellationToken);

        var content = protector.UnprotectAttachment(image.ContentProtected);
        auditLogger.Record("clinical.mindmap.image-viewed", nameof(MindMapImage), image.Id.ToString());
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return new MindMapImageContent(content, image.ContentType);
    }

    /// <summary>Mesmo critério do prontuário: papel Psychologist (403) e vínculo ativo com o paciente (404).</summary>
    private async Task<TenantInfo> EnsureClinicalAccessAsync(Guid patientId, CancellationToken cancellationToken)
    {
        var tenant = EnsurePsychologist();
        var isAssigned = await clinicalAccess.IsAssignedAsync(patientId, tenant.UserId, cancellationToken);
        return AccessRules.CanAccessClinical(tenant, isAssigned) ? tenant : throw new NotFoundException("Paciente não encontrado.");
    }

    private TenantInfo EnsurePsychologist()
    {
        var tenant = tenantContext.Required;
        return tenant.IsInRole(OrganizationRole.Psychologist)
            ? tenant
            : throw new ForbiddenAccessException("O mapa mental é restrito a psicólogos vinculados ao paciente.");
    }

    private async Task<MindMapDto> ToDtoAsync(PatientMindMap map, CancellationToken cancellationToken)
    {
        var document = JsonSerializer.Deserialize<StoredDocument>(protector.UnprotectText(map.ContentProtected), Json)
            ?? new StoredDocument([], []);
        var updatedBy = await queries.GetUserNameAsync(map.UpdatedByUserId, cancellationToken);
        return new MindMapDto(map.Version, document.Nodes, document.Edges, map.UpdatedAtUtc, updatedBy);
    }
}
