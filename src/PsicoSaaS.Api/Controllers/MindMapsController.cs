using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PsicoSaaS.Api.Auth;
using PsicoSaaS.Application.MindMaps;
using PsicoSaaS.Domain.Exceptions;

namespace PsicoSaaS.Api.Controllers;

public sealed class UploadMindMapImageForm
{
    [Required(ErrorMessage = "Selecione a imagem.")]
    public IFormFile? File { get; init; }
}

/// <summary>
/// Mapa mental clínico do paciente (blocos, conexões e anexos dos atendimentos). Mesmo sigilo do
/// prontuário: só psicólogos vinculados; conteúdo criptografado; imagens só por este endpoint.
/// </summary>
[ApiController]
[Authorize(Policy = Policies.ClinicalAccess)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class MindMapsController(IMindMapService mindMaps) : ControllerBase
{
    /// <summary>Margem sobre o limite de 5 MB para o envelope multipart.</summary>
    private const long MaxRequestBytes = 6L * 1024 * 1024;

    [HttpGet("api/patients/{patientId:guid}/mind-map")]
    [Produces("application/json")]
    [ProducesResponseType<MindMapDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<MindMapDto>> Get(Guid patientId, CancellationToken cancellationToken) =>
        Ok(await mindMaps.GetAsync(patientId, cancellationToken));

    /// <summary>Grava o mapa inteiro a partir da versão lida; outra gravação no meio responde 409.</summary>
    [HttpPut("api/patients/{patientId:guid}/mind-map")]
    [Produces("application/json")]
    [RequestSizeLimit(2 * 1024 * 1024)]
    [ProducesResponseType<MindMapDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<MindMapDto>> Save(Guid patientId, SaveMindMapRequest request, CancellationToken cancellationToken) =>
        Ok(await mindMaps.SaveAsync(patientId, request, cancellationToken));

    /// <summary>Registros finalizados, áudios e imagens do paciente que podem ser anexados ao mapa.</summary>
    [HttpGet("api/patients/{patientId:guid}/mind-map/material")]
    [Produces("application/json")]
    [ProducesResponseType<MindMapMaterialDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<MindMapMaterialDto>> Material(Guid patientId, CancellationToken cancellationToken) =>
        Ok(await mindMaps.GetMaterialAsync(patientId, cancellationToken));

    [HttpPost("api/patients/{patientId:guid}/mind-map/images")]
    [Consumes("multipart/form-data")]
    [Produces("application/json")]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    [ProducesResponseType<MindMapImageDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<MindMapImageDto>> UploadImage(Guid patientId, [FromForm] UploadMindMapImageForm form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        var file = form.File!;
        if (file.Length == 0 || file.Length > MindMapLimits.MaxImageBytes)
        {
            throw new BusinessRuleException("mindmap.image-size", $"A imagem deve ter até {MindMapLimits.MaxImageBytes / (1024 * 1024)} MB.");
        }

        byte[] content;
        await using (var stream = file.OpenReadStream())
        using (var buffer = new MemoryStream((int)file.Length))
        {
            await stream.CopyToAsync(buffer, cancellationToken);
            content = buffer.ToArray();
        }

        var contentType = MindMapImageValidator.DetectContentType(content.AsSpan(0, Math.Min(content.Length, 16)))
            ?? throw new BusinessRuleException("mindmap.image-format", "Formato não suportado. Envie uma imagem PNG, JPEG ou WebP.");

        var image = await mindMaps.UploadImageAsync(patientId, new MindMapImageUpload(content, contentType), cancellationToken);
        return StatusCode(StatusCodes.Status201Created, image);
    }

    /// <summary>Imagem descriptografada (o navegador a exibe por blob URL). Acesso auditado.</summary>
    [HttpGet("api/mind-map-images/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Image(Guid id, CancellationToken cancellationToken)
    {
        var image = await mindMaps.ReadImageAsync(id, cancellationToken);
        return File(image.Content, image.ContentType);
    }
}
