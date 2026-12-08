using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PsicoSaaS.Api.Auth;
using PsicoSaaS.Application.Appointments;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Application.Finance;

namespace PsicoSaaS.Api.Controllers;

/// <summary>
/// Cobranças e pagamentos manuais (Owner, ClinicAdmin, Financial). Registrar pagamento não
/// representa confirmação bancária: é um lançamento feito por usuário autorizado.
/// </summary>
[ApiController]
[Authorize(Policy = Policies.FinanceAccess)]
[Produces("application/json")]
public sealed class FinanceController(IFinanceService financeService) : ControllerBase
{
    /// <summary>
    /// Filtros: status (inclui Overdue, derivado), somente com saldo (open), paciente, consulta, psicólogo, nome do
    /// paciente (search) e vencimento. Ordem: sort=DueDateAsc para a mais antiga primeiro.
    /// </summary>
    [HttpGet("api/charges")]
    [ProducesResponseType<PagedResult<ChargeDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<ChargeDto>>> List([FromQuery] ChargeListQuery query, CancellationToken cancellationToken) =>
        Ok(await financeService.ListChargesAsync(query, cancellationToken));

    [HttpGet("api/charges/{id:guid}")]
    [ProducesResponseType<ChargeDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ChargeDto>> Get(Guid id, CancellationToken cancellationToken) =>
        Ok(await financeService.GetChargeAsync(id, cancellationToken));

    /// <summary>Gera cobrança para consulta não cancelada (uma ativa por consulta).</summary>
    [HttpPost("api/charges")]
    [ProducesResponseType<ChargeDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ChargeDto>> Create(CreateChargeRequest request, CancellationToken cancellationToken)
    {
        var charge = await financeService.CreateChargeAsync(request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = charge.Id }, charge);
    }

    /// <summary>Pagamento integral ou parcial; não pode ultrapassar o saldo. 409 em conflito de concorrência.</summary>
    [HttpPost("api/charges/{id:guid}/payments")]
    [ProducesResponseType<ChargeDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ChargeDto>> RegisterPayment(Guid id, RegisterPaymentRequest request, CancellationToken cancellationToken) =>
        Ok(await financeService.RegisterPaymentAsync(id, request, cancellationToken));

    [HttpPost("api/charges/{id:guid}/cancel")]
    [ProducesResponseType<ChargeDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ChargeDto>> Cancel(Guid id, ChargeReasonRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Ok(await financeService.CancelChargeAsync(id, request.Reason, cancellationToken));
    }

    /// <summary>Estorno simulado (registro manual) de cobrança com pagamentos.</summary>
    [HttpPost("api/charges/{id:guid}/refund")]
    [ProducesResponseType<ChargeDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ChargeDto>> Refund(Guid id, ChargeReasonRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Ok(await financeService.RefundChargeAsync(id, request.Reason, cancellationToken));
    }

    /// <summary>Resumo do período (padrão: mês atual, horário de Brasília).</summary>
    [HttpGet("api/finance/summary")]
    [ProducesResponseType<FinanceSummaryDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<FinanceSummaryDto>> Summary(DateOnly? from, DateOnly? to, CancellationToken cancellationToken) =>
        Ok(await financeService.GetSummaryAsync(from, to, cancellationToken));

    /// <summary>Recebido e faturado por mês (padrão: 6 meses terminando no mês atual; máximo 12).</summary>
    [HttpGet("api/finance/monthly")]
    [ProducesResponseType<IReadOnlyList<MonthlyTotalsDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<IReadOnlyList<MonthlyTotalsDto>>> Monthly(DateOnly? until, int? months, CancellationToken cancellationToken) =>
        Ok(await financeService.GetMonthlyTotalsAsync(until, months, cancellationToken));

    /// <summary>Pagamentos lançados no período (padrão: mês atual), mais recentes primeiro; estornados ficam de fora.</summary>
    [HttpGet("api/finance/payments")]
    [ProducesResponseType<PagedResult<PaymentListItemDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PagedResult<PaymentListItemDto>>> Payments([FromQuery] PaymentListQuery query, CancellationToken cancellationToken) =>
        Ok(await financeService.ListPaymentsAsync(query, cancellationToken));

    /// <summary>Consultas do período ainda sem cobrança ativa (para gerar cobranças).</summary>
    [HttpGet("api/finance/billable-appointments")]
    [ProducesResponseType<IReadOnlyList<AppointmentDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AppointmentDto>>> Billable([FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken cancellationToken) =>
        Ok(await financeService.ListBillableAppointmentsAsync(from, to, cancellationToken));
}
