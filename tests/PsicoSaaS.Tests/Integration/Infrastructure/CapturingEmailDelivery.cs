using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using PsicoSaaS.Application.Abstractions;

namespace PsicoSaaS.Tests.Integration.Infrastructure;

/// <summary>
/// Caixa de saída em memória (substitui a entrega de e-mails nos testes). Instância única porque a
/// API de testes é compartilhada por toda a execução e o <see cref="ClinicScenario"/> é estático.
/// </summary>
public sealed partial class CapturingEmailDelivery : IEmailDelivery
{
    public static CapturingEmailDelivery Shared { get; } = new();

    private readonly ConcurrentQueue<EmailMessage> _messages = new();

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        _messages.Enqueue(message);
        return Task.CompletedTask;
    }

    public IReadOnlyList<EmailMessage> For(string email) =>
        _messages.Where(m => string.Equals(m.To, email, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>Último link do frontend enviado ao e-mail com o caminho informado (ex.: "/convite").</summary>
    public Uri LatestLink(string email, string path)
    {
        var link = For(email)
            .Select(m => LinkPattern().Match(m.Body))
            .Where(m => m.Success)
            .Select(m => new Uri(m.Value))
            .LastOrDefault(uri => uri.AbsolutePath == path);
        Assert.NotNull(link);
        return link;
    }

    [GeneratedRegex(@"https?://\S+")]
    private static partial Regex LinkPattern();
}
