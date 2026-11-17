namespace PsicoSaaS.Application.Finance;

/// <summary>Dados administrativos para pedir a um provedor um link de pagamento de uma cobrança.</summary>
public sealed record PaymentLinkRequest(Guid ChargeId, decimal Amount, DateOnly DueDate, string Description);

/// <summary>Resposta do provedor: referência externa e endereço de pagamento para enviar ao paciente.</summary>
public sealed record PaymentLinkResult(string ProviderReference, Uri PaymentUrl);

/// <summary>
/// Ponto de extensão para um gateway de pagamento real (especificação §10.2). <b>Sem implementação no MVP</b>:
/// pagamentos são lançamentos manuais feitos por um usuário autorizado e nada no sistema simula confirmação
/// bancária (um teste de arquitetura impede implementações enquanto a integração não existir).
/// </summary>
/// <remarks>
/// Uma integração futura deve: criar o link sem dados clínicos (só valor, vencimento e descrição administrativa);
/// confirmar pagamentos apenas por webhook assinado e idempotente (a mesma notificação não gera dois
/// <c>Payment</c>); registrar a referência do provedor na auditoria; e manter o lançamento manual disponível.
/// </remarks>
public interface IPaymentGateway
{
    Task<PaymentLinkResult> CreatePaymentLinkAsync(PaymentLinkRequest request, CancellationToken cancellationToken);
}
