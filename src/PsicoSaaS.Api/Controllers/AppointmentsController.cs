using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PsicoSaaS.Api.Auth;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Common;

namespace PsicoSaaS.Api.Controllers;

/// <summary>
/// Agenda da organização ativa. Horários trafegam em UTC (respostas) ou com fuso explícito
/// (requisições); a exibição em America/Sao_Paulo é responsabilidade do frontend.
/// </summary>
[ApiController]
[Route("api/appointments")]
[Produces("application/json")]
public sealed class AppointmentsController(IAppointmentService appointmentService) : ControllerBase
{
    /// <summary>Consultas que se sobrepõem ao período [from, to) — até 62 dias.</summary>
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<AppointmentDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<IReadOnlyList<AppointmentDto>>> List([FromQuery] AppointmentRangeQuery query, CancellationToken cancellationToken) =>
        Ok(await appointmentService.ListAsync(query, cancellationToken));

    /// <summary>Histórico de consultas do paciente (mais recentes primeiro).</summary>
    [HttpGet("/api/patients/{patientId:guid}/appointments")]
    [ProducesResponseType<PagedResult<AppointmentDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PagedResult<AppointmentDto>>> ListForPatient(Guid patientId, int? page, int? pageSize, CancellationToken cancellationToken) =>
        Ok(await appointmentService.ListForPatientAsync(patientId, page, pageSize, cancellationToken));

    [HttpGet("{id:guid}")]
    [ProducesResponseType<AppointmentDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AppointmentDto>> Get(Guid id, CancellationToken cancellationToken) =>
        Ok(await appointmentService.GetAsync(id, cancellationToken));

    [HttpPost]
    [Authorize(Policy = Policies.AppointmentsWrite)]
    [ProducesResponseType<AppointmentDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AppointmentDto>> Create(CreateAppointmentRequest request, CancellationToken cancellationToken)
    {
        var appointment = await appointmentService.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = appointment.Id }, appointment);
    }

    /// <summary>Reagenda/edita consulta agendada ou confirmada.</summary>
    [HttpPut("{id:guid}")]
    [Authorize(Policy = Policies.AppointmentsWrite)]
    [ProducesResponseType<AppointmentDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AppointmentDto>> Update(Guid id, UpdateAppointmentRequest request, CancellationToken cancellationToken) =>
        Ok(await appointmentService.UpdateAsync(id, request, cancellationToken));

    [HttpPost("{id:guid}/confirm")]
    [Authorize(Policy = Policies.AppointmentsWrite)]
    [ProducesResponseType<AppointmentDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AppointmentDto>> Confirm(Guid id, CancellationToken cancellationToken) =>
        Ok(await appointmentService.ConfirmAsync(id, cancellationToken));

    /// <summary>Cancela preservando o histórico (não há exclusão física de consultas).</summary>
    [HttpPost("{id:guid}/cancel")]
    [Authorize(Policy = Policies.AppointmentsWrite)]
    [ProducesResponseType<AppointmentDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AppointmentDto>> Cancel(Guid id, CancelAppointmentRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Ok(await appointmentService.CancelAsync(id, request.Reason, cancellationToken));
    }

    [HttpPost("{id:guid}/complete")]
    [Authorize(Policy = Policies.AppointmentsWrite)]
    [ProducesResponseType<AppointmentDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AppointmentDto>> Complete(Guid id, CancellationToken cancellationToken) =>
        Ok(await appointmentService.CompleteAsync(id, cancellationToken));

    [HttpPost("{id:guid}/no-show")]
    [Authorize(Policy = Policies.AppointmentsWrite)]
    [ProducesResponseType<AppointmentDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AppointmentDto>> NoShow(Guid id, CancellationToken cancellationToken) =>
        Ok(await appointmentService.MarkNoShowAsync(id, cancellationToken));
}
