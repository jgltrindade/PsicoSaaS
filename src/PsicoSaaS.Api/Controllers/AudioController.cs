using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using PsicoSaaS.Api.Auth;
using PsicoSaaS.Application.Clinical;
using PsicoSaaS.Domain.Exceptions;
using PsicoSaaS.Infrastructure.FileStorage;

namespace PsicoSaaS.Api.Controllers;

public sealed class UploadAudioForm
{
    [Required(ErrorMessage = "Selecione o arquivo de áudio.")]
    public IFormFile? File { get; init; }

    /// <summary>Confirmação de ciência/autorização da gravação (obrigatória).</summary>
    public bool ConsentConfirmed { get; init; }

    [Range(1, 36_000, ErrorMessage = "Duração inválida.")]
    public int? DurationSeconds { get; init; }
}

/// <summary>
/// Gravações de áudio. Os bytes são criptografados antes de ir para o disco e só saem
/// descriptografados por este endpoint autenticado e autorizado — nunca por URL pública.
/// </summary>
[ApiController]
[Authorize(Policy = Policies.ClinicalAccess)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AudioController(IClinicalRecordService clinicalService, IOptions<AudioStorageOptions> storageOptions) : ControllerBase
{
    /// <summary>Margem sobre o limite de 25 MB para o envelope multipart.</summary>
    private const long MaxRequestBytes = 27L * 1024 * 1024;

    [HttpGet("api/appointments/{appointmentId:guid}/audio")]
    [Produces("application/json")]
    [ProducesResponseType<IReadOnlyList<AudioRecordingDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AudioRecordingDto>>> List(Guid appointmentId, CancellationToken cancellationToken) =>
        Ok(await clinicalService.ListAudioAsync(appointmentId, cancellationToken));

    [HttpPost("api/appointments/{appointmentId:guid}/audio")]
    [Consumes("multipart/form-data")]
    [Produces("application/json")]
    [RequestSizeLimit(MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxRequestBytes)]
    [ProducesResponseType<AudioRecordingDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AudioRecordingDto>> Upload(Guid appointmentId, [FromForm] UploadAudioForm form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        var file = form.File!;
        var maxBytes = storageOptions.Value.MaxSizeBytes;
        if (file.Length == 0 || file.Length > maxBytes)
        {
            throw new BusinessRuleException("audio.size", $"O áudio deve ter até {maxBytes / (1024 * 1024)} MB.");
        }

        byte[] content;
        await using (var stream = file.OpenReadStream())
        using (var buffer = new MemoryStream((int)file.Length))
        {
            await stream.CopyToAsync(buffer, cancellationToken);
            content = buffer.ToArray();
        }

        var contentType = AudioFileValidator.Validate(file.ContentType, file.FileName, content.AsSpan(0, Math.Min(content.Length, 16)).ToArray())
            ?? throw new BusinessRuleException("audio.format", "Formato não suportado. Envie áudio WebM, OGG, MP3, M4A/MP4 ou WAV.");

        var recording = await clinicalService.UploadAudioAsync(
            appointmentId,
            new AudioUpload(content, contentType, form.DurationSeconds, form.ConsentConfirmed),
            cancellationToken);

        return StatusCode(StatusCodes.Status201Created, recording);
    }

    /// <summary>Áudio descriptografado (suporta Range para avançar/voltar no player). Acesso auditado.</summary>
    [HttpGet("api/audio/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Play(Guid id, CancellationToken cancellationToken)
    {
        var audio = await clinicalService.ReadAudioAsync(id, cancellationToken);
        return File(audio.Content, audio.ContentType, enableRangeProcessing: true);
    }

    /// <summary>Exclusão pelo autor: remove o arquivo criptografado e marca os metadados como excluídos.</summary>
    [HttpDelete("api/audio/{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        await clinicalService.DeleteAudioAsync(id, cancellationToken);
        return NoContent();
    }
}
