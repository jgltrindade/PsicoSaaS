using System.Collections.Concurrent;
using PsicoSaaS.Application.Auth;

namespace PsicoSaaS.Tests.Integration.Infrastructure;

/// <summary>Captura os links de redefinição em memória (substitui a caixa de saída nos testes).</summary>
public sealed class CapturingPasswordResetDelivery : IPasswordResetDelivery
{
    private readonly ConcurrentQueue<PasswordResetMessage> _messages = new();

    public Task DeliverAsync(PasswordResetMessage message, CancellationToken cancellationToken)
    {
        _messages.Enqueue(message);
        return Task.CompletedTask;
    }

    public IReadOnlyList<PasswordResetMessage> For(string email) =>
        _messages.Where(m => string.Equals(m.Email, email, StringComparison.OrdinalIgnoreCase)).ToList();
}
