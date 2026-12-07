using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PsicoSaaS.Api.Auth;
using PsicoSaaS.Application.Clinical;

namespace PsicoSaaS.Api.Controllers;

/// <summary>
/// Prontuário (registro clínico textual criptografado). Exige papel Psychologist (403 para
/// demais papéis) e vínculo ativo com o paciente (404 sem vínculo). Respostas não são cacheadas.
/// </summary>
[ApiController]
[Authorize(Policy = Policies.ClinicalAccess)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Produces("application/json")]
public sealed class ClinicalRecordsController(IClinicalRecordService clinicalService) : ControllerBase
{
    [HttpGet("api/patients/{patientId:guid}/clinical-records")]
    [ProducesResponseType<IReadOnlyList<ClinicalRecordSummaryDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<ClinicalRecordSummaryDto>>> ListForPatient(Guid patientId, CancellationToken cancellationToken) =>
        Ok(await clinicalService.ListForPatientAsync(patientId, cancellationToken));

    /// <summary>Cria um rascunho. Com consulta informada, ela deve ser do paciente e do próprio psicólogo.</summary>
    [HttpPost("api/patients/{patientId:guid}/clinical-records")]
    [ProducesResponseType<ClinicalRecordDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ClinicalRecordDto>> Create(Guid patientId, CreateClinicalRecordRequest request, CancellationToken cancellationToken)
    {
        var record = await clinicalService.CreateAsync(patientId, request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = record.Id }, record);
    }

    /// <summary>Registro com conteúdo descriptografado. A leitura é auditada.</summary>
    [HttpGet("api/clinical-records/{id:guid}")]
    [ProducesResponseType<ClinicalRecordDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClinicalRecordDto>> Get(Guid id, CancellationToken cancellationToken) =>
        Ok(await clinicalService.GetAsync(id, cancellationToken));

    /// <summary>Registro da consulta; 204 quando ainda não há registro.</summary>
    [HttpGet("api/appointments/{appointmentId:guid}/clinical-record")]
    [ProducesResponseType<ClinicalRecordDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClinicalRecordDto>> GetForAppointment(Guid appointmentId, CancellationToken cancellationToken)
    {
        var record = await clinicalService.GetForAppointmentAsync(appointmentId, cancellationToken);
        return record is null ? NoContent() : Ok(record);
    }

    /// <summary>Número da sessão e "Para lembrar" (último registro finalizado antes desta consulta).</summary>
    [HttpGet("api/appointments/{appointmentId:guid}/clinical-context")]
    [ProducesResponseType<ClinicalSessionContextDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClinicalSessionContextDto>> SessionContext(Guid appointmentId, CancellationToken cancellationToken) =>
        Ok(await clinicalService.GetSessionContextAsync(appointmentId, cancellationToken));

    [HttpPut("api/clinical-records/{id:guid}")]
    [ProducesResponseType<ClinicalRecordDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ClinicalRecordDto>> UpdateDraft(Guid id, UpdateClinicalRecordRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Ok(await clinicalService.UpdateDraftAsync(id, request.Content, request.NextSessionNotes, cancellationToken));
    }

    /// <summary>Finaliza o registro: a partir daí, só adendos com justificativa.</summary>
    [HttpPost("api/clinical-records/{id:guid}/finalize")]
    [ProducesResponseType<ClinicalRecordDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ClinicalRecordDto>> FinalizeRecord(Guid id, CancellationToken cancellationToken) =>
        Ok(await clinicalService.FinalizeAsync(id, cancellationToken));

    [HttpPost("api/clinical-records/{id:guid}/addenda")]
    [ProducesResponseType<ClinicalRecordDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ClinicalRecordDto>> AddAddendum(Guid id, CreateAddendumRequest request, CancellationToken cancellationToken) =>
        Ok(await clinicalService.AddAddendumAsync(id, request, cancellationToken));
}
