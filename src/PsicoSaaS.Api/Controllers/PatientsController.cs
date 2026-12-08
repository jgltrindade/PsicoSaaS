using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PsicoSaaS.Api.Auth;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Application.Patients;

namespace PsicoSaaS.Api.Controllers;

/// <summary>
/// Dados administrativos de pacientes da organização ativa. Psicólogos sem papel administrativo
/// enxergam apenas pacientes vinculados; recursos fora do escopo respondem 404.
/// </summary>
[ApiController]
[Route("api/patients")]
[Produces("application/json")]
public sealed class PatientsController(IPatientService patientService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<PatientListItemDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<PatientListItemDto>>> List([FromQuery] PatientListQuery query, CancellationToken cancellationToken) =>
        Ok(await patientService.ListAsync(query, cancellationToken));

    /// <summary>Contagens do topo da lista (mesmo escopo dela); valores financeiros só para papéis financeiros.</summary>
    [HttpGet("summary")]
    [ProducesResponseType<PatientSummaryDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PatientSummaryDto>> Summary([FromQuery] Guid? professionalUserId, CancellationToken cancellationToken) =>
        Ok(await patientService.GetSummaryAsync(professionalUserId, cancellationToken));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<PatientDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PatientDetailDto>> Get(Guid id, CancellationToken cancellationToken) =>
        Ok(await patientService.GetAsync(id, cancellationToken));

    [HttpPost]
    [Authorize(Policy = Policies.PatientsWrite)]
    [ProducesResponseType<PatientDetailDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PatientDetailDto>> Create(CreatePatientRequest request, CancellationToken cancellationToken)
    {
        var patient = await patientService.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = patient.Id }, patient);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = Policies.PatientsWrite)]
    [ProducesResponseType<PatientDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PatientDetailDto>> Update(Guid id, UpdatePatientRequest request, CancellationToken cancellationToken) =>
        Ok(await patientService.UpdateAsync(id, request, cancellationToken));

    /// <summary>Vincula um psicólogo da organização ao paciente (base do acesso clínico).</summary>
    [HttpPost("{id:guid}/assignments")]
    [Authorize(Policy = Policies.PatientAssignmentsManage)]
    [ProducesResponseType<PatientDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PatientDetailDto>> Assign(Guid id, AssignProfessionalRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Ok(await patientService.AssignProfessionalAsync(id, request.ProfessionalUserId!.Value, cancellationToken));
    }

    /// <summary>Encerra o vínculo (o histórico é preservado).</summary>
    [HttpDelete("{id:guid}/assignments/{professionalUserId:guid}")]
    [Authorize(Policy = Policies.PatientAssignmentsManage)]
    [ProducesResponseType<PatientDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PatientDetailDto>> Unassign(Guid id, Guid professionalUserId, CancellationToken cancellationToken) =>
        Ok(await patientService.UnassignProfessionalAsync(id, professionalUserId, cancellationToken));
}
