using PsicoSaaS.Application.Abstractions;

namespace PsicoSaaS.Infrastructure.Clinical;

/// <summary>
/// Implementação padrão: transcrição desativada no MVP. Nenhum áudio é enviado a serviços externos.
/// </summary>
public sealed class DisabledTranscriptionService : ITranscriptionService
{
    public bool IsEnabled => false;

    public Task<string> TranscribeAsync(byte[] audio, string contentType, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Transcrição automática não está disponível nesta versão.");
}
