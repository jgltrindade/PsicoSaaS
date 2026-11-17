namespace PsicoSaaS.Application.Abstractions;

/// <summary>E-mail em texto simples. Pode conter links com segredo (convite, redefinição): nunca registrar em log.</summary>
public sealed record EmailMessage(string To, string Subject, string Body);

/// <summary>
/// Entrega de e-mails transacionais. Não há provedor real no protótipo: em Development a mensagem é
/// gravada na caixa de saída local; fora dele, a entrega fica desativada.
/// </summary>
public interface IEmailDelivery
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}
