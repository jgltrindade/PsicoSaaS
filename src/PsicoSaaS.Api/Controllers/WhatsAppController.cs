using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PsicoSaaS.Api.Auth;
using PsicoSaaS.Application.Common;
using PsicoSaaS.Application.WhatsApp;

namespace PsicoSaaS.Api.Controllers;

/// <summary>
/// Lembretes de cobrança por WhatsApp (somente conteúdo administrativo/financeiro). O modo usado é
/// sempre visível na resposta: Demo/Simulated (link wa.me para envio manual) ou MetaCloud/Submitted.
/// </summary>
[ApiController]
[Authorize(Policy = Policies.FinanceAccess)]
[Produces("application/json")]
public sealed class WhatsAppController(IWhatsAppService whatsAppService) : ControllerBase
{
    [HttpPost("api/charges/{id:guid}/send-whatsapp")]
    [ProducesResponseType<WhatsAppMessageDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<WhatsAppMessageDto>> SendChargeReminder(Guid id, CancellationToken cancellationToken) =>
        Ok(await whatsAppService.SendChargeReminderAsync(id, cancellationToken));

    /// <summary>Descarta um lembrete que o sistema não enviou (simulado ou com falha). Ele continua no histórico.</summary>
    [HttpPost("api/whatsapp/messages/{id:guid}/discard")]
    [ProducesResponseType<WhatsAppMessageDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<WhatsAppMessageDto>> Discard(Guid id, CancellationToken cancellationToken) =>
        Ok(await whatsAppService.DiscardAsync(id, cancellationToken));

    [HttpGet("api/whatsapp/messages")]
    [ProducesResponseType<PagedResult<WhatsAppMessageDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<WhatsAppMessageDto>>> List([FromQuery] WhatsAppMessageQuery query, CancellationToken cancellationToken) =>
        Ok(await whatsAppService.ListAsync(query, cancellationToken));
}
